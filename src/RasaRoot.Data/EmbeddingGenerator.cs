using Azure.AI.OpenAI;
using System.ClientModel;

namespace RasaRoot.Data;

public static class EmbeddingGenerator
{
    public static async Task<float[]> EmbedAsync(AzureOpenAIOptions options, string text, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.Endpoint) || string.IsNullOrWhiteSpace(options.ApiKey))
            return HashTextEmbedder.Embed(text);

        var client = new AzureOpenAIClient(new Uri(options.Endpoint), new ApiKeyCredential(options.ApiKey));
        var embeddingClient = client.GetEmbeddingClient(options.EmbeddingDeploymentName);
        var embeddingResult = await embeddingClient.GenerateEmbeddingAsync(text, cancellationToken: cancellationToken);
        float[] vector = embeddingResult.Value.ToFloats().ToArray();
        if (vector.Length != HashTextEmbedder.Dimensions)
            throw new InvalidOperationException($"Embedding length was {vector.Length}; expected {HashTextEmbedder.Dimensions}.");
        return vector;
    }

    public static string Source(AzureOpenAIOptions options) =>
        string.IsNullOrWhiteSpace(options.Endpoint) || string.IsNullOrWhiteSpace(options.ApiKey)
            ? "hash"
            : "azure";
}
