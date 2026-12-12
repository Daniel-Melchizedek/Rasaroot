using System.Text.Json.Serialization;

namespace RasaRoot.Data;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClaimStatus
{
    Match,
    PartialMatch,
    Contradicted,
    Unknown
}

public sealed record QueryConstraints(
    string DishFamily,
    string? Region,
    List<string> Textures,
    List<string> Flavors,
    List<string> Ingredients,
    List<string> Avoid)
{
    public static QueryConstraints Empty(string dishFamily) =>
        new(dishFamily, null, [], [], [], []);
}

public sealed record EvidencePath(
    string DishFamily,
    string RegionalVariant,
    List<string> VerifiedAttributes,
    List<string> MissingAttributes,
    List<string> ContradictedAttributes,
    string? MenuItemName,
    string? EvidenceText,
    string? MenuItemDescription = null,
    string? RestaurantName = null,
    EvidenceSourceDetails? Source = null);

public sealed record EvidenceSourceDetails(
    string? Name,
    string? Url,
    string? VerifiedAt,
    bool IsIllustrative);

public sealed record CandidateResult(
    string VariantName,
    ClaimStatus Status,
    double Score,
    EvidencePath Path);

public sealed record QueryResponse(
    QueryConstraints Constraints,
    List<CandidateResult> Candidates,
    string Explanation,
    string? ClarificationQuestion = null);

public sealed record QueryRequest(string? Query, List<string>? History);

public sealed record QueryProgressEvent(
    string Type,
    string Stage,
    string Message,
    QueryConstraints? Constraints = null,
    List<CandidateResult>? Candidates = null,
    CandidateResult? Candidate = null,
    QueryResponse? Response = null,
    int? ErrorStatusCode = null);
