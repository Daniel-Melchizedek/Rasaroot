using Microsoft.Extensions.Options;
using RasaRoot.Api.Services;
using RasaRoot.Data;

namespace RasaRoot.Tests;

public sealed class SolutionImprovementTests
{
    [Fact]
    public void Intent_DoesNotReuseOldFamilyForUnsupportedDish()
    {
        Assert.Throws<NoDishFamilyException>(() => IntentService.ExtractLocal("cake", ["Show me biryani"]));
        Assert.Equal(CulinaryVocabulary.BananaChips,
            IntentService.ExtractLocal("the sweet one", ["Show me banana chips"]).DishFamily);
    }

    [Fact]
    public void GenericFamilyRequest_AsksForStyleAndDetailedRequestDoesNot()
    {
        var generic = QueryConstraints.Empty(CulinaryVocabulary.BananaChips);
        var candidates = new[]
        {
            Candidate("Kaya Varuthathu", "Kerala Banana Chips"),
            Candidate("Sharkkara Varatti", "Sharkkara Varatti Special")
        };

        Assert.Contains("Which banana-chip style", ClarificationService.QuestionIfNeeded(generic, candidates));
        Assert.Null(ClarificationService.QuestionIfNeeded(generic with { Flavors = ["Salty"] }, candidates));
    }

    [Fact]
    public async Task ListingsHaveDistinctRestaurantEvidenceAndAvoidedSweetIsContradicted()
    {
        string storePath = Path.Combine(Path.GetTempPath(), $"rasaroot_improvements_{Guid.NewGuid():N}.rl");
        try
        {
            var loader = new SeedLoader(
                Options.Create(new RelateOptions { StorePath = storePath }),
                Options.Create(new AzureOpenAIOptions()),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<SeedLoader>.Instance);
            await loader.LoadAsync();

            var graph = new GraphService(
                Options.Create(new RelateOptions { StorePath = storePath }),
                Options.Create(new AzureOpenAIOptions()));
            List<CandidateResult> listings = await graph.FindVariantsByConstraintsAsync(QueryConstraints.Empty(CulinaryVocabulary.BananaChips));
            Assert.Equal(8, listings.Count);
            Assert.Equal(8, listings.Select(candidate => candidate.Path.MenuItemName).Distinct(StringComparer.OrdinalIgnoreCase).Count());

            CandidateResult kaya = listings.Single(candidate => candidate.Path.MenuItemName == "Kerala Banana Chips");
            EvidencePath kayaPath = await graph.BuildEvidencePathAsync(
                QueryConstraints.Empty(CulinaryVocabulary.BananaChips), kaya.VariantName, kaya.Path.MenuItemName);
            Assert.Equal("Kerala Kitchen Bengaluru", kayaPath.RestaurantName);
            Assert.True(kayaPath.Source?.IsIllustrative);
            Assert.Null(kayaPath.Source?.Url);

            CandidateResult sweetListing = listings.Single(candidate => candidate.Path.MenuItemName == "Sharkkara Varatti Special");
            var avoidSweet = QueryConstraints.Empty(CulinaryVocabulary.BananaChips) with { Avoid = ["Sweet"] };
            EvidencePath sweetPath = await graph.BuildEvidencePathAsync(avoidSweet, sweetListing.VariantName, sweetListing.Path.MenuItemName);
            Assert.Equal(ClaimStatus.Contradicted, GraphService.AssignClaimStatus(sweetPath));
            Assert.Contains(sweetPath.ContradictedAttributes, value => value.Contains("avoided attribute Sweet", StringComparison.OrdinalIgnoreCase));

            var jaggeryRequest = QueryConstraints.Empty(CulinaryVocabulary.BananaChips) with { Flavors = ["Jaggery sweetness"] };
            EvidencePath jaggeryPath = await graph.BuildEvidencePathAsync(jaggeryRequest, sweetListing.VariantName, sweetListing.Path.MenuItemName);
            Assert.Contains("Jaggery sweetness", jaggeryPath.VerifiedAttributes);

            List<CandidateResult> aliasHits = await graph.FindCandidatesByHybridSearchAsync(
                QueryConstraints.Empty(CulinaryVocabulary.BananaChips), "upperi");
            Assert.Contains(aliasHits, candidate => candidate.Path.MenuItemName == "Upperi Chips");
        }
        finally
        {
            TryDeleteStore(storePath);
        }
    }

    private static CandidateResult Candidate(string variant, string menuItem) => new(
        variant, ClaimStatus.Unknown, 0.5,
        new EvidencePath(CulinaryVocabulary.BananaChips, variant, [], [], [], menuItem, null));

    private static void TryDeleteStore(string storePath)
    {
        try
        {
            if (File.Exists(storePath)) File.Delete(storePath);
            if (Directory.Exists(storePath)) Directory.Delete(storePath, recursive: true);
        }
        catch { /* Best-effort cleanup for a temporary test store. */ }
    }
}
