using System.ClientModel;
using System.Text.Json;
using Azure.AI.OpenAI;
using Microsoft.Extensions.Options;
using OpenAI.Chat;
using RasaRoot.Data;

namespace RasaRoot.Api.Services;

public sealed class ExplanationService
{
    private readonly AzureOpenAIOptions _options;

    public ExplanationService(IOptions<AzureOpenAIOptions> options) => _options = options.Value;

    public async Task<string> GenerateExplanationAsync(
        QueryConstraints constraints,
        IReadOnlyList<CandidateResult> candidates,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.Endpoint) || string.IsNullOrWhiteSpace(_options.ApiKey))
            return ExplainLocally(constraints, candidates);

        var client = new AzureOpenAIClient(new Uri(_options.Endpoint), new ApiKeyCredential(_options.ApiKey));
        var chat = client.GetChatClient(_options.DeploymentName);
        string evidence = JsonSerializer.Serialize(new
        {
            constraints,
            candidates = candidates.Take(6).Select(candidate => new
            {
                candidate.VariantName,
                status = candidate.Status.ToString(),
                candidate.Path.VerifiedAttributes,
                candidate.Path.MissingAttributes,
                candidate.Path.ContradictedAttributes,
                candidate.Path.MenuItemName,
                candidate.Path.EvidenceText
            })
        });

        var completion = await chat.CompleteChatAsync(
            [
                new SystemChatMessage("Explain the food-identity result using only the supplied graph evidence. Name specific ingredients and preparation details that appear in evidence. State missing requested details explicitly. Do not invent facts. Keep the answer to a few sentences."),
                new UserChatMessage(evidence)
            ],
            cancellationToken: cancellationToken);

        return completion.Value.Content.FirstOrDefault()?.Text ?? ExplainLocally(constraints, candidates);
    }

    public static string ExplainLocally(QueryConstraints constraints, IReadOnlyList<CandidateResult> candidates)
    {
        if (candidates.Count == 0)
            return $"I couldn't find a graph candidate for {constraints.DishFamily}. Try a broader description.";

        CandidateResult? match = candidates.FirstOrDefault(candidate => candidate.Status == ClaimStatus.Match);
        if (match is not null)
        {
            string evidence = string.IsNullOrWhiteSpace(match.Path.EvidenceText)
                ? "the linked menu evidence supports the requested details"
                : $"the menu evidence says: “{match.Path.EvidenceText}”";
            string additional = candidates
                .Where(candidate => candidate.Status is ClaimStatus.Unknown or ClaimStatus.Contradicted)
                .Select(candidate => candidate.Status == ClaimStatus.Contradicted
                    ? $"{candidate.VariantName} is contradicted ({string.Join(", ", candidate.Path.ContradictedAttributes)})."
                    : $"{candidate.VariantName} remains Unknown because the evidence does not verify the requested attributes.")
                .FirstOrDefault() ?? "";
            return $"{match.VariantName} is a Match: {evidence} {additional}".Trim();
        }

        CandidateResult? contradicted = candidates.FirstOrDefault(candidate => candidate.Status == ClaimStatus.Contradicted);
        if (contradicted is not null)
            return $"{contradicted.VariantName} conflicts with your request: {string.Join(", ", contradicted.Path.ContradictedAttributes)}. The graph does not verify a matching variant yet.";

        CandidateResult? partial = candidates.FirstOrDefault(candidate => candidate.Status == ClaimStatus.PartialMatch);
        if (partial is not null)
        {
            string verified = string.Join(", ", partial.Path.VerifiedAttributes);
            string missing = string.Join(", ", partial.Path.MissingAttributes);
            return $"{partial.VariantName} is a Partial Match: evidence verifies {verified}, but does not verify {missing}.";
        }

        return $"I found {string.Join(", ", candidates.Take(4).Select(candidate => candidate.VariantName))}, but the linked evidence does not verify the details in your request yet.";
    }
}
