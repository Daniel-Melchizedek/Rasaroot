using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Relate.Net;

namespace RasaRoot.Data;

/// <summary>
/// Loads seed.cypher into the Relate store on first run, creates indexes, and optionally
/// populates vector embeddings via Azure OpenAI.
/// </summary>
public sealed class SeedLoader
{
    private readonly RelateOptions _relateOptions;
    private readonly AzureOpenAIOptions _openAiOptions;
    private readonly ILogger<SeedLoader> _logger;

    public SeedLoader(
        IOptions<RelateOptions> relateOptions,
        IOptions<AzureOpenAIOptions> openAiOptions,
        ILogger<SeedLoader> logger)
    {
        _relateOptions = relateOptions.Value;
        _openAiOptions = openAiOptions.Value;
        _logger = logger;
    }

    /// <summary>
    /// Opens the store, checks whether seed data already exists, loads seed.cypher if not,
    /// creates indexes, and optionally generates embeddings.
    /// </summary>
    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        string storePath = ResolveStorePath(_relateOptions.StorePath);
        _logger.LogInformation("Opening Relate store at {StorePath}", storePath);

        // Ensure the data directory exists so the store can be created.
        string? dir = Path.GetDirectoryName(storePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var db = await RelateDatabase.OpenAsync(storePath, cancellationToken);
        using var conn = db.Connect();

        // Check if already seeded.
        var checkResult = await conn.QueryAsync(
            "MATCH (df:DishFamily) RETURN count(df) AS n",
            cancellationToken: cancellationToken);
        long existingCount = checkResult.Scalar<long>();
        if (existingCount >= 2)
        {
            _logger.LogInformation("Store already seeded ({Count} DishFamily nodes found). Skipping seed data.", existingCount);
        }
        else
        {
            _logger.LogInformation("Seeding store...");
            await RunSeedAsync(conn, cancellationToken);
            _logger.LogInformation("Seed data loaded successfully.");
        }

        await MarkUnattributedSeedEvidenceAsync(conn, cancellationToken);
        await GenerateEmbeddingsAsync(conn, cancellationToken);
        await GenerateMenuItemEmbeddingsAsync(conn, cancellationToken);
        await CreateIndexesAsync(conn, cancellationToken);

        await db.CheckpointAsync(cancellationToken);
    }

    private async Task RunSeedAsync(RelateConnection conn, CancellationToken cancellationToken)
    {
        string seedFile = FindSeedFile();
        string seedContent = await File.ReadAllTextAsync(seedFile, cancellationToken);

        // Split on ";\n" or ";\r\n", keeping each statement clean.
        string[] statements = seedContent
            .Split(new[] { ";\r\n", ";\n" }, StringSplitOptions.RemoveEmptyEntries);

        using var tx = conn.BeginTransaction();
        foreach (string raw in statements)
        {
            string stmt = raw.Trim();
            if (string.IsNullOrWhiteSpace(stmt))
                continue;
            await tx.QueryAsync(stmt, cancellationToken: cancellationToken);
        }
        await tx.CommitAsync(cancellationToken);
    }

    private async Task CreateIndexesAsync(RelateConnection conn, CancellationToken cancellationToken)
    {
        _logger.LogInformation("Creating indexes...");

        // Dotted option keys need backticks. See https://relatedb.ai/docs/reference/cypher/search/
        await conn.QueryAsync(
            "CREATE FULLTEXT INDEX variant_fulltext IF NOT EXISTS FOR (v:RegionalVariant) ON EACH [v.name, v.description] OPTIONS {indexConfig: {`fulltext.analyzer`: 'standard-folding'}}",
            cancellationToken: cancellationToken);

        await conn.QueryAsync(
            "CREATE FULLTEXT INDEX menuitem_fulltext IF NOT EXISTS FOR (m:MenuItem) ON EACH [m.name, m.description] OPTIONS {indexConfig: {`fulltext.analyzer`: 'standard-folding'}}",
            cancellationToken: cancellationToken);

        await conn.QueryAsync(
            "CREATE FULLTEXT INDEX localalias_fulltext IF NOT EXISTS FOR (a:LocalAlias) ON EACH [a.alias] OPTIONS {indexConfig: {`fulltext.analyzer`: 'standard-folding'}}",
            cancellationToken: cancellationToken);

        await conn.QueryAsync(
            "CREATE VECTOR INDEX variant_embedding IF NOT EXISTS FOR (v:RegionalVariant) ON (v.descriptionEmbedding) OPTIONS {indexConfig: {`vector.dimensions`: 1536, `vector.similarity_function`: 'cosine'}}",
            cancellationToken: cancellationToken);

        await conn.QueryAsync(
            "CREATE VECTOR INDEX menuitem_embedding IF NOT EXISTS FOR (m:MenuItem) ON (m.descriptionEmbedding) OPTIONS {indexConfig: {`vector.dimensions`: 1536, `vector.similarity_function`: 'cosine'}}",
            cancellationToken: cancellationToken);

        _logger.LogInformation("Indexes created.");
    }

    private async Task GenerateEmbeddingsAsync(RelateConnection conn, CancellationToken cancellationToken)
    {
        string source = EmbeddingGenerator.Source(_openAiOptions);
        _logger.LogInformation("Generating {Source} embeddings for variants missing descriptionEmbedding.", source);

        var result = await conn.QueryAsync(
            "MATCH (v:RegionalVariant) WHERE v.descriptionEmbedding IS NULL OR v.embeddingSource IS NULL OR v.embeddingSource <> $source RETURN v.name AS name, v.description AS description",
            new { source },
            cancellationToken);

        foreach (var record in result)
        {
            string name = record.Get<string>("name") ?? string.Empty;
            string description = record.Get<string>("description") ?? string.Empty;
            string text = $"{name}. {description}";
            float[] vector = await EmbeddingGenerator.EmbedAsync(_openAiOptions, text, cancellationToken);

            await conn.QueryAsync(
                "MATCH (v:RegionalVariant {name: $name}) SET v.descriptionEmbedding = $embedding, v.embeddingSource = $source",
                new { name, embedding = CypherVector.FromSingles(vector), source },
                cancellationToken);

            _logger.LogInformation("Embedded variant: {Name}", name);
        }
    }

    private async Task GenerateMenuItemEmbeddingsAsync(RelateConnection conn, CancellationToken cancellationToken)
    {
        string source = EmbeddingGenerator.Source(_openAiOptions);
        _logger.LogInformation("Generating {Source} embeddings for menu items missing descriptionEmbedding.", source);

        var result = await conn.QueryAsync(
            "MATCH (m:MenuItem) WHERE m.descriptionEmbedding IS NULL OR m.embeddingSource IS NULL OR m.embeddingSource <> $source RETURN m.name AS name, m.description AS description",
            new { source },
            cancellationToken);

        foreach (var record in result)
        {
            string name = record.Get<string>("name") ?? string.Empty;
            string description = record.Get<string>("description") ?? string.Empty;
            float[] vector = await EmbeddingGenerator.EmbedAsync(_openAiOptions, $"{name}. {description}", cancellationToken);

            await conn.QueryAsync(
                "MATCH (m:MenuItem {name: $name}) SET m.descriptionEmbedding = $embedding, m.embeddingSource = $source",
                new { name, embedding = CypherVector.FromSingles(vector), source },
                cancellationToken);

            _logger.LogInformation("Embedded menu item: {Name}", name);
        }
    }

    private static async Task MarkUnattributedSeedEvidenceAsync(RelateConnection conn, CancellationToken cancellationToken)
    {
        await conn.QueryAsync(
            "MATCH (e:EvidenceSource) WHERE e.isIllustrative IS NULL AND e.sourceUrl IS NULL AND e.sourceName IS NULL " +
            "SET e.sourceName = 'RasaRoot illustrative demo seed', e.isIllustrative = true",
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Walks up from AppContext.BaseDirectory to find the solution root (directory that
    /// contains RasaRoot.slnx or RasaRoot.sln), then joins the configured store path.
    /// </summary>
    public static string ResolveStorePath(string storePath)
    {
        if (Path.IsPathRooted(storePath))
            return storePath;

        string solutionRoot = FindSolutionRoot();
        return Path.GetFullPath(Path.Combine(solutionRoot, storePath));
    }

    private static string FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (dir.GetFiles("RasaRoot.slnx").Length > 0 || dir.GetFiles("RasaRoot.sln").Length > 0)
                return dir.FullName;
            dir = dir.Parent!;
        }
        return AppContext.BaseDirectory;
    }

    private static string FindSeedFile()
    {
        // The seed file is copied to the output directory alongside the assembly.
        string local = Path.Combine(AppContext.BaseDirectory, "seed.cypher");
        if (File.Exists(local))
            return local;

        // Fallback: walk up the directory tree looking for the Data project source.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, "src", "RasaRoot.Data", "seed.cypher");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent!;
        }

        throw new FileNotFoundException("seed.cypher not found in output directory or source tree.", local);
    }
}
