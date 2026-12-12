using Microsoft.Extensions.Options;
using Relate.Net;
using RasaRoot.Data;

namespace RasaRoot.Api.Services;

/// <summary>Searches dish-family listings and traces each result to its own linked evidence.</summary>
public sealed class GraphService
{
    private const int SearchLimit = 20;
    private const int RrfConstant = 60;
    private readonly RelateOptions _relateOptions;
    private readonly AzureOpenAIOptions _openAiOptions;

    public GraphService(IOptions<RelateOptions> relateOptions, IOptions<AzureOpenAIOptions> openAiOptions)
    {
        _relateOptions = relateOptions.Value;
        _openAiOptions = openAiOptions.Value;
    }

    public async Task<List<CandidateResult>> FindVariantsByConstraintsAsync(
        QueryConstraints constraints,
        CancellationToken cancellationToken = default)
    {
        List<ListingFacts> listings = await LoadFamilyListingsAsync(constraints.DishFamily, cancellationToken);
        return RankDeterministic(listings, constraints);
    }

    public async Task<List<CandidateResult>> FindCandidatesByHybridSearchAsync(
        QueryConstraints constraints,
        string queryText,
        CancellationToken cancellationToken = default)
    {
        float[] queryEmbedding = await EmbeddingGenerator.EmbedAsync(_openAiOptions, queryText, cancellationToken);
        if (queryEmbedding.Length != HashTextEmbedder.Dimensions)
            throw new InvalidOperationException($"Embedding length was {queryEmbedding.Length}; expected {HashTextEmbedder.Dimensions}.");

        List<ListingFacts> listings = await LoadFamilyListingsAsync(constraints.DishFamily, cancellationToken);
        var byMenuName = listings.ToDictionary(item => item.MenuItemName, StringComparer.OrdinalIgnoreCase);
        string storePath = SeedLoader.ResolveStorePath(_relateOptions.StorePath);
        using var db = RelateDatabase.OpenReadOnly(storePath);
        using var conn = db.Connect();

        var vectorRows = await conn.QueryAsync(
            "MATCH (m:MenuItem) SEARCH m IN (VECTOR INDEX menuitem_embedding FOR $embedding LIMIT $limit) SCORE AS score RETURN m.name AS name, score ORDER BY score DESC",
            new { embedding = CypherVector.FromSingles(queryEmbedding), limit = SearchLimit }, cancellationToken);
        var textRows = await conn.QueryAsync(
            "MATCH (m:MenuItem) SEARCH m IN (FULLTEXT INDEX menuitem_fulltext FOR $query LIMIT $limit) SCORE AS score RETURN m.name AS name, score ORDER BY score DESC",
            new { query = queryText, limit = SearchLimit }, cancellationToken);
        var aliasRows = await conn.QueryAsync(
            "MATCH (a:LocalAlias) SEARCH a IN (FULLTEXT INDEX localalias_fulltext FOR $query LIMIT $limit) SCORE AS score RETURN a.alias AS alias, score ORDER BY score DESC",
            new { query = queryText, limit = SearchLimit }, cancellationToken);

        var fused = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        AddRrfRanks(vectorRows.Select(row => row.Get<string>("name") ?? ""), 0.5, byMenuName.Keys, fused);
        AddRrfRanks(textRows.Select(row => row.Get<string>("name") ?? ""), 0.35, byMenuName.Keys, fused);

        // Alias hits belong to the regional variant. Lift that hit to every concrete
        // menu listing connected to that variant, retaining listing identity.
        int aliasRank = 0;
        foreach (var row in aliasRows)
        {
            string alias = row.Get<string>("alias") ?? "";
            var aliasListings = listings.Where(item => item.Aliases.Contains(alias, StringComparer.OrdinalIgnoreCase));
            foreach (ListingFacts listing in aliasListings)
                fused[listing.MenuItemName] = fused.GetValueOrDefault(listing.MenuItemName) + 0.15 * 61 / (RrfConstant + aliasRank + 1);
            aliasRank++;
        }

        return fused
            .Where(pair => byMenuName.ContainsKey(pair.Key))
            .Select(pair => EmptyCandidate(byMenuName[pair.Key], pair.Value))
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Path.MenuItemName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static List<CandidateResult> MergeAndDeduplicate(
        IEnumerable<CandidateResult> deterministic,
        IEnumerable<CandidateResult> hybrid)
    {
        List<CandidateResult> relationshipRank = deterministic
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Path.MenuItemName ?? candidate.VariantName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        List<CandidateResult> searchRank = hybrid
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Path.MenuItemName ?? candidate.VariantName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var byListing = new Dictionary<string, CandidateResult>(StringComparer.OrdinalIgnoreCase);
        foreach (CandidateResult candidate in relationshipRank.Concat(searchRank))
        {
            string key = candidate.Path.MenuItemName ?? candidate.VariantName;
            if (!byListing.ContainsKey(key))
                byListing[key] = candidate;
        }

        var relationshipPositions = Positions(relationshipRank);
        var searchPositions = Positions(searchRank);
        return byListing.Select(pair =>
            {
                double score = 0;
                if (relationshipPositions.TryGetValue(pair.Key, out int graphPosition))
                    score += 0.5 * 61 / (RrfConstant + graphPosition + 1);
                if (searchPositions.TryGetValue(pair.Key, out int searchPosition))
                    score += 0.5 * 61 / (RrfConstant + searchPosition + 1);
                return pair.Value with { Score = score };
            })
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Path.MenuItemName ?? candidate.VariantName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, int> Positions(IEnumerable<CandidateResult> candidates) => candidates
        .Select((candidate, position) => new
        {
            Key = candidate.Path.MenuItemName ?? candidate.VariantName,
            Position = position
        })
        .GroupBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(group => group.Key, group => group.First().Position, StringComparer.OrdinalIgnoreCase);

    public async Task<EvidencePath> BuildEvidencePathAsync(
        QueryConstraints constraints,
        string variantName,
        string? menuItemName,
        CancellationToken cancellationToken = default)
    {
        ListingFacts? listing = (await LoadFamilyListingsAsync(constraints.DishFamily, cancellationToken))
            .FirstOrDefault(item => item.VariantName.Equals(variantName, StringComparison.OrdinalIgnoreCase)
                && (menuItemName is null || item.MenuItemName.Equals(menuItemName, StringComparison.OrdinalIgnoreCase)));
        var requested = constraints.Textures.Concat(constraints.Flavors).Concat(constraints.Ingredients)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (listing is null)
            return new EvidencePath(constraints.DishFamily, variantName, [], requested, [], menuItemName, null);

        string evidenceText = listing.EvidenceText ?? "";
        var verified = requested.Where(attribute => Supports(evidenceText, attribute)).ToList();
        var missing = requested.Except(verified, StringComparer.OrdinalIgnoreCase).ToList();
        var contradicted = new List<string>();

        if (!string.IsNullOrWhiteSpace(constraints.Region)
            && !listing.Places.Contains(constraints.Region, StringComparer.OrdinalIgnoreCase))
        {
            contradicted.Add($"regional variant is linked to {string.Join(", ", listing.Places)} rather than requested {constraints.Region}");
        }

        foreach ((string requestedAttribute, string opposite) in CulinaryVocabulary.Opposites)
        {
            if (requested.Contains(requestedAttribute, StringComparer.OrdinalIgnoreCase)
                && Supports(evidenceText, opposite))
                contradicted.Add($"evidence supports {opposite}, which conflicts with requested {requestedAttribute}");
        }

        foreach (string avoided in constraints.Avoid)
        {
            if (Supports(evidenceText, avoided))
                contradicted.Add($"evidence supports avoided attribute {avoided}");
        }

        return new EvidencePath(
            constraints.DishFamily,
            listing.VariantName,
            verified,
            missing,
            contradicted.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            listing.MenuItemName,
            listing.EvidenceText,
            listing.MenuItemDescription,
            listing.RestaurantName,
            new EvidenceSourceDetails(listing.SourceName, listing.SourceUrl, listing.VerifiedAt, listing.IsIllustrative));
    }

    public static ClaimStatus AssignClaimStatus(EvidencePath path)
    {
        if (path.ContradictedAttributes.Count > 0)
            return ClaimStatus.Contradicted;
        if (path.VerifiedAttributes.Count > 0 && path.MissingAttributes.Count == 0)
            return ClaimStatus.Match;
        if (path.VerifiedAttributes.Count > 0)
            return ClaimStatus.PartialMatch;
        return ClaimStatus.Unknown;
    }

    private async Task<List<ListingFacts>> LoadFamilyListingsAsync(string dishFamily, CancellationToken cancellationToken)
    {
        string storePath = SeedLoader.ResolveStorePath(_relateOptions.StorePath);
        using var db = RelateDatabase.OpenReadOnly(storePath);
        using var conn = db.Connect();
        var rows = await conn.QueryAsync(
            "MATCH (df:DishFamily {name: $dishFamily})-[:HAS_VARIANT]->(v:RegionalVariant)<-[:CLAIMS_STYLE]-(m:MenuItem) " +
            "OPTIONAL MATCH (m)-[:OFFERED_BY]->(r:Restaurant) " +
            "OPTIONAL MATCH (m)-[:SUPPORTED_BY]->(e:EvidenceSource) " +
            "OPTIONAL MATCH (v)-[:ORIGINATES_IN]->(p:Place) " +
            "OPTIONAL MATCH (v)-[:HAS_TEXTURE]->(t:Texture) " +
            "OPTIONAL MATCH (v)-[:HAS_FLAVOR]->(f:FlavorProfile) " +
            "OPTIONAL MATCH (v)-[:USES]->(i:Ingredient) " +
            "OPTIONAL MATCH (v)-[:PREPARED_BY]->(pm:PreparationMethod) " +
            "OPTIONAL MATCH (v)-[:KNOWN_AS]->(a:LocalAlias) " +
            "RETURN v.name AS variantName, m.name AS menuItemName, m.description AS menuItemDescription, " +
            "r.name AS restaurantName, e.text AS evidenceText, e.sourceName AS sourceName, " +
            "e.sourceUrl AS sourceUrl, e.verifiedAt AS verifiedAt, e.isIllustrative AS isIllustrative, " +
            "collect(DISTINCT p.name) AS places, collect(DISTINCT t.name) AS textures, " +
            "collect(DISTINCT f.name) AS flavors, collect(DISTINCT i.name) AS ingredients, " +
            "collect(DISTINCT pm.name) AS methods, collect(DISTINCT a.alias) AS aliases " +
            "ORDER BY menuItemName",
            new { dishFamily }, cancellationToken);

        return rows.Select(row => new ListingFacts(
            row.Get<string>("variantName") ?? "",
            row.Get<string>("menuItemName") ?? "",
            row.Get<string>("menuItemDescription") ?? "",
            row.Get<string>("restaurantName") ?? "",
            row.Get<string>("evidenceText") ?? "",
            row.Get<string>("sourceName"),
            row.Get<string>("sourceUrl"),
            row.Get<string>("verifiedAt"),
            row.Get<bool?>("isIllustrative") ?? false,
            Strings(row, "places"),
            Strings(row, "textures").Concat(Strings(row, "flavors")).Concat(Strings(row, "ingredients")).Concat(Strings(row, "methods")).ToList(),
            Strings(row, "aliases"))).ToList();
    }

    private static List<CandidateResult> RankDeterministic(List<ListingFacts> listings, QueryConstraints constraints)
    {
        var requested = constraints.Textures.Concat(constraints.Flavors).Concat(constraints.Ingredients)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return listings.Select(listing =>
            {
                int supported = requested.Count(attribute => Supports(listing.EvidenceText, attribute));
                bool regionMatches = string.IsNullOrWhiteSpace(constraints.Region)
                    || listing.Places.Contains(constraints.Region, StringComparer.OrdinalIgnoreCase);
                bool avoidMatches = constraints.Avoid.Any(attribute => Supports(listing.EvidenceText, attribute));
                double score = requested.Count == 0
                    ? (regionMatches ? 0.55 : 0.1)
                    : 0.7 * supported / requested.Count + (regionMatches && !string.IsNullOrWhiteSpace(constraints.Region) ? 0.2 : 0);
                if (avoidMatches) score *= 0.05;
                return EmptyCandidate(listing, score);
            })
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Path.MenuItemName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool Supports(string text, string canonical)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (canonical.Equals("Sweet", StringComparison.OrdinalIgnoreCase))
            return (CulinaryVocabulary.Mentions(text, canonical) || CulinaryVocabulary.Mentions(text, "Jaggery sweetness"))
                && !CulinaryVocabulary.Negates(text, canonical);
        if (canonical.Equals("Coconut-oil aroma", StringComparison.OrdinalIgnoreCase))
            return (CulinaryVocabulary.Mentions(text, canonical) || text.Contains("coconut oil", StringComparison.OrdinalIgnoreCase))
                && !CulinaryVocabulary.Negates(text, canonical);
        if (canonical.Equals("Jaggery sweetness", StringComparison.OrdinalIgnoreCase))
            return (CulinaryVocabulary.Mentions(text, canonical) || text.Contains("jaggery", StringComparison.OrdinalIgnoreCase))
                && !CulinaryVocabulary.Negates(text, "Jaggery");
        if (canonical.Equals("Salty", StringComparison.OrdinalIgnoreCase))
            return (CulinaryVocabulary.Mentions(text, canonical) || text.Contains("salt", StringComparison.OrdinalIgnoreCase))
                && !CulinaryVocabulary.Negates(text, canonical);
        return CulinaryVocabulary.Mentions(text, canonical) && !CulinaryVocabulary.Negates(text, canonical);
    }

    private static void AddRrfRanks(
        IEnumerable<string> names,
        double weight,
        IEnumerable<string> validNames,
        Dictionary<string, double> fused)
    {
        var allowed = validNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int rank = 0;
        foreach (string name in names)
        {
            if (allowed.Contains(name))
                fused[name] = fused.GetValueOrDefault(name) + weight * 61 / (RrfConstant + rank + 1);
            rank++;
        }
    }

    private static CandidateResult EmptyCandidate(ListingFacts listing, double score) =>
        new(listing.VariantName, ClaimStatus.Unknown, score,
            new EvidencePath("", listing.VariantName, [], [], [], listing.MenuItemName, null, listing.MenuItemDescription, listing.RestaurantName));

    private static List<string> Strings(RelateRecord row, string key) => row.Get<List<string>>(key) ?? [];

    private sealed record ListingFacts(
        string VariantName,
        string MenuItemName,
        string MenuItemDescription,
        string RestaurantName,
        string EvidenceText,
        string? SourceName,
        string? SourceUrl,
        string? VerifiedAt,
        bool IsIllustrative,
        List<string> Places,
        List<string> Attributes,
        List<string> Aliases);
}
