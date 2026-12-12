using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using RasaRoot.Data;

namespace RasaRoot.Tests;

public class SeedLoaderTests
{
    private static SeedLoader CreateLoader(string storePath)
    {
        var relateOptions = Options.Create(new RelateOptions { StorePath = storePath });
        var openAiOptions = Options.Create(new AzureOpenAIOptions()); // no endpoint → skip embeddings
        return new SeedLoader(relateOptions, openAiOptions, NullLogger<SeedLoader>.Instance);
    }

    [Fact]
    public async Task SeedLoader_RunTwice_ProducesSameNodeCount()
    {
        string storePath = Path.Combine(Path.GetTempPath(), $"rasaroot_test_{Guid.NewGuid():N}.rl");
        try
        {
            var loader = CreateLoader(storePath);

            await loader.LoadAsync();
            long countAfterFirst = await QueryNodeCount(storePath);

            await loader.LoadAsync();
            long countAfterSecond = await QueryNodeCount(storePath);

            Assert.Equal(countAfterFirst, countAfterSecond);
        }
        finally
        {
            TryDeleteStore(storePath);
        }
    }

    [Fact]
    public async Task SeedLoader_CreatesTwoDishFamilies()
    {
        string storePath = Path.Combine(Path.GetTempPath(), $"rasaroot_test_{Guid.NewGuid():N}.rl");
        try
        {
            var loader = CreateLoader(storePath);
            await loader.LoadAsync();

            long count = await QueryScalar(storePath, "MATCH (df:DishFamily) RETURN count(df) AS n");
            Assert.Equal(2L, count);
        }
        finally
        {
            TryDeleteStore(storePath);
        }
    }

    [Fact]
    public async Task SeedLoader_CreatesSixRegionalVariants()
    {
        string storePath = Path.Combine(Path.GetTempPath(), $"rasaroot_test_{Guid.NewGuid():N}.rl");
        try
        {
            var loader = CreateLoader(storePath);
            await loader.LoadAsync();

            long count = await QueryScalar(storePath, "MATCH (v:RegionalVariant) RETURN count(v) AS n");
            Assert.Equal(6L, count);
        }
        finally
        {
            TryDeleteStore(storePath);
        }
    }

    // --- helpers ---

    private static async Task<long> QueryNodeCount(string storePath)
    {
        return await QueryScalar(storePath, "MATCH (n) RETURN count(n) AS n");
    }

    private static async Task<long> QueryScalar(string storePath, string cypher)
    {
        using var db = await Relate.Net.RelateDatabase.OpenAsync(storePath);
        using var conn = db.Connect();
        var result = await conn.QueryAsync(cypher);
        return result.Scalar<long>();
    }

    private static void TryDeleteStore(string storePath)
    {
        try
        {
            if (File.Exists(storePath))
                File.Delete(storePath);

            // Relate stores are directories sometimes; clean up if so.
            if (Directory.Exists(storePath))
                Directory.Delete(storePath, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }
}
