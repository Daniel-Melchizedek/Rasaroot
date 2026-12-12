using RasaRoot.Data;

namespace RasaRoot.Api.Services;

/// <summary>Asks a short follow-up when a family is known but the request has no distinguishing clues.</summary>
public static class ClarificationService
{
    public static string? QuestionIfNeeded(QueryConstraints constraints, IReadOnlyList<CandidateResult> candidates)
    {
        bool hasClues = !string.IsNullOrWhiteSpace(constraints.Region)
            || constraints.Textures.Count > 0
            || constraints.Flavors.Count > 0
            || constraints.Ingredients.Count > 0
            || constraints.Avoid.Count > 0;
        if (hasClues || candidates.Any(candidate => candidate.Status == ClaimStatus.Match)
            || !candidates.Select(candidate => candidate.VariantName).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any())
            return null;

        return constraints.DishFamily.Equals(CulinaryVocabulary.BananaChips, StringComparison.OrdinalIgnoreCase)
            ? "Which banana-chip style do you mean: thin and salty Kaya Varuthathu, or sweet, jaggery-coated Sharkkara Varatti?"
            : "Which biryani style do you mean: Bengaluru Donne, Ambur, Hyderabadi, or Dindigul?";
    }
}
