using System.ClientModel;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure.AI.OpenAI;
using Microsoft.Extensions.Options;
using OpenAI.Chat;
using RasaRoot.Data;

namespace RasaRoot.Api.Services;

public sealed class NoDishFamilyException : Exception
{
    public NoDishFamilyException()
        : base("This graph supports Banana Chips and Biryani. I couldn't match the current message to either dish.")
    {
    }
}

public sealed class IntentExtractionException : Exception
{
    public IntentExtractionException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

public sealed class IntentService
{
    private readonly AzureOpenAIOptions _options;

    public IntentService(IOptions<AzureOpenAIOptions> options)
    {
        _options = options.Value;
    }

    public async Task<QueryConstraints> ExtractConstraintsAsync(string query, IReadOnlyList<string>? history, CancellationToken cancellationToken)
    {
        QueryConstraints local = ExtractLocal(query, history);
        if (string.IsNullOrWhiteSpace(_options.Endpoint) || string.IsNullOrWhiteSpace(_options.ApiKey))
            return local;

        try
        {
            var client = new AzureOpenAIClient(new Uri(_options.Endpoint), new ApiKeyCredential(_options.ApiKey));
            var chat = client.GetChatClient(_options.DeploymentName);
            var completion = await chat.CompleteChatAsync(
                [
                    new SystemChatMessage(SystemPrompt),
                    new UserChatMessage(BuildUserPrompt(query, history))
                ],
                new ChatCompletionOptions
                {
                    ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat(
                        "query_constraints",
                        BinaryData.FromString(JsonSchema),
                        jsonSchemaIsStrict: true)
                },
                cancellationToken);

            string json = completion.Value.Content[0].Text;
            return ParseModelJson(json, local);
        }
        catch (Exception ex) when (ex is ClientResultException or HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new IntentExtractionException(ex.Message, ex);
        }
    }

    public static QueryConstraints ExtractLocal(string query, IEnumerable<string>? history = null)
    {
        string dish = DetectDish(query, history)
            ?? throw new NoDishFamilyException();

        string scrubbed = query;
        var avoid = new List<string>();
        foreach (string canonical in CulinaryVocabulary.DistinctNames)
        {
            foreach (string token in TokensForAvoid(canonical))
            {
                var pattern = $@"\bnot\s+(?:the\s+)?(?:a\s+)?{Regex.Escape(token)}\b";
                if (!Regex.IsMatch(scrubbed, pattern, RegexOptions.IgnoreCase))
                    continue;
                if (!avoid.Contains(canonical, StringComparer.OrdinalIgnoreCase))
                    avoid.Add(canonical);
                scrubbed = Regex.Replace(scrubbed, pattern, " ", RegexOptions.IgnoreCase);
            }
        }

        string? region = null;
        var textures = new List<string>();
        var flavors = new List<string>();
        var ingredients = new List<string>();

        foreach (string canonical in CulinaryVocabulary.DistinctNames)
        {
            if (avoid.Contains(canonical, StringComparer.OrdinalIgnoreCase))
                continue;
            if (!CulinaryVocabulary.Mentions(scrubbed, canonical))
                continue;

            switch (CulinaryVocabulary.Kind(canonical))
            {
                case "place":
                    region ??= canonical;
                    break;
                case "texture":
                    Add(textures, canonical);
                    break;
                case "flavor":
                    Add(flavors, canonical);
                    break;
                case "ingredient":
                    Add(ingredients, canonical);
                    break;
            }
        }

        return new QueryConstraints(dish, region, textures, flavors, ingredients, avoid);
    }

    private static QueryConstraints ParseModelJson(string json, QueryConstraints local)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string? region = CulinaryVocabulary.Canonical(ReadString(root, "region")) ?? local.Region;
        if (CulinaryVocabulary.Kind(region ?? "") != "place")
            region = local.Region;

        return new QueryConstraints(
            local.DishFamily,
            region,
            Prefer(ReadList(root, "textures"), local.Textures),
            Prefer(ReadList(root, "flavors"), local.Flavors),
            Prefer(ReadList(root, "ingredients"), local.Ingredients),
            Prefer(ReadList(root, "avoid"), local.Avoid));
    }

    private static List<string> Prefer(List<string> model, List<string> local) =>
        model.Count > 0 ? model : local;

    private static string? DetectDish(string query, IEnumerable<string>? history)
    {
        string current = query.ToLowerInvariant();
        string? currentFamily = DetectExplicitDish(current);
        if (currentFamily is not null)
            return currentFamily;

        if (!IsContextualRefinement(current))
            return null;

        foreach (string previous in (history ?? []).Reverse())
        {
            string prior = previous.ToLowerInvariant();
            string? previousFamily = DetectExplicitDish(prior);
            if (previousFamily is not null)
                return previousFamily;

            // Do not carry stale context through a new or unrelated topic.
            if (!IsContextualRefinement(prior))
                return null;
        }

        return InferDishFromStandaloneClues(current);
    }

    private static string? InferDishFromStandaloneClues(string text)
    {
        // These clue groups are distinctive in the current two-family graph and keep
        // the clue-only demo prompts useful when they are run in a fresh conversation.
        if (Regex.IsMatch(text, @"\b(kerala|coconut|jaggery|festive|sweet|nendran|raw banana|ripe banana)\b"))
            return CulinaryVocabulary.BananaChips;
        if (Regex.IsMatch(text, @"\b(bengaluru|bangalore|hyderabad|ambur|dindigul|rice|basmati|seeraga|pepper|dum|curd)\b"))
            return CulinaryVocabulary.Biryani;
        return null;
    }

    private static string? DetectExplicitDish(string text)
    {
        if (HasBiryani(text))
            return CulinaryVocabulary.Biryani;
        if (HasBanana(text))
            return CulinaryVocabulary.BananaChips;
        return null;
    }

    private static bool IsContextualRefinement(string text)
    {
        string[] tokens = Regex.Matches(text, "[a-z0-9]+")
            .Select(match => match.Value)
            .ToArray();
        if (tokens.Length == 0)
            return false;

        bool hasFoodClue = false;
        foreach (string token in tokens)
        {
            if (FollowUpWords.Contains(token))
                continue;
            if (IsKnownFoodClue(token))
            {
                hasFoodClue = true;
                continue;
            }
            return false;
        }

        return hasFoodClue;
    }

    private static bool IsKnownFoodClue(string token) =>
        CulinaryVocabulary.IsKnownToken(token) ||
        (token.EndsWith("er", StringComparison.Ordinal) && CulinaryVocabulary.IsKnownToken(token[..^2])) ||
        (token.EndsWith("ier", StringComparison.Ordinal) && CulinaryVocabulary.IsKnownToken(token[..^3] + "y"));

    private static readonly HashSet<string> FollowUpWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "i", "you", "we", "it", "this", "that", "one", "ones",
        "kind", "style", "version", "option", "something", "actually", "want", "would",
        "like", "prefer", "looking", "for", "show", "find", "give", "get", "make", "maybe",
        "please", "with", "and", "but", "not", "no", "less", "more", "very", "slightly",
        "little", "bit", "of", "to", "is", "are", "do", "can", "be", "try", "another",
        "instead", "rather", "than", "as", "same", "different", "quite", "just", "wanting"
    };

    private static bool HasBiryani(string text) =>
        Regex.IsMatch(text, @"\b(biryani|donne|hyderabadi|ambur|dindigul|thalappakatti)\b");

    private static bool HasBanana(string text) =>
        Regex.IsMatch(text, @"\b(banana|chips|chip|kaya|sharkkara|upperi|varuthathu|varatti)\b");

    private static IEnumerable<string> TokensForAvoid(string canonical)
    {
        yield return canonical;
        if (canonical.Equals("Sweet", StringComparison.OrdinalIgnoreCase))
            yield return "sweet";
        if (canonical.Equals("Jaggery sweetness", StringComparison.OrdinalIgnoreCase))
            yield return "jaggery";
        if (canonical.Equals("Salty", StringComparison.OrdinalIgnoreCase))
            yield return "salty";
    }

    private static void Add(List<string> list, string value)
    {
        if (!list.Contains(value, StringComparer.OrdinalIgnoreCase))
            list.Add(value);
    }

    private static string BuildUserPrompt(string query, IReadOnlyList<string>? history)
    {
        string prior = history is { Count: > 0 }
            ? "Earlier user messages:\n" + string.Join("\n", history.Select(h => "- " + h)) + "\n\n"
            : "";
        return prior + "Current message:\n" + query;
    }

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static List<string> ReadList(JsonElement root, string name)
    {
        var list = new List<string>();
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array)
            return list;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                continue;
            string? canonical = CulinaryVocabulary.Canonical(item.GetString());
            if (canonical is not null)
                Add(list, canonical);
        }

        return list;
    }

    private const string SystemPrompt = """
        You extract culinary constraints for an Indian regional-food graph.
        Dish families: "Banana Chips" (Kaya Varuthathu, Sharkkara Varatti) and "Biryani" (Ambur Biryani, Donne Biryani, Hyderabadi Biryani, Dindigul Biryani).
        Use only these place names when a place is mentioned: Kerala, Bengaluru, Hyderabad, Ambur, Dindigul.
        Map Bangalore to Bengaluru, short-grain rice to Seeraga samba rice, long-grain or basmati to Basmati rice.
        Map thin/crisp to "Thin and crisp", salty to Salty, coconut-oil aroma to "Coconut-oil aroma", sweet to Sweet, jaggery or festive to "Jaggery sweetness".
        Phrases like "not sweet" go in avoid, not flavors.
        The current message is authoritative. Reuse a family from history only for a clear clue-only refinement that does not name a different dish. If the current message names a dish outside the two families, leave dishFamily empty even when history contains a supported dish.
        Return empty strings or empty arrays when the user did not specify that constraint. dishFamily is "" when no family is recognisable.
        """;

    private const string JsonSchema = """
        {
          "type": "object",
          "properties": {
            "dishFamily": { "type": "string" },
            "region": { "type": "string" },
            "textures": { "type": "array", "items": { "type": "string" } },
            "flavors": { "type": "array", "items": { "type": "string" } },
            "ingredients": { "type": "array", "items": { "type": "string" } },
            "avoid": { "type": "array", "items": { "type": "string" } }
          },
          "required": ["dishFamily", "region", "textures", "flavors", "ingredients", "avoid"],
          "additionalProperties": false
        }
        """;
}
