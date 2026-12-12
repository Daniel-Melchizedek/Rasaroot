using System.Text.RegularExpressions;

namespace RasaRoot.Data;

/// <summary>
/// Canonical graph names shared by intent extraction and evidence matching.
/// Unknown phrases are dropped so they do not become constraints no variant can satisfy.
/// </summary>
public static class CulinaryVocabulary
{
    public const string BananaChips = "Banana Chips";
    public const string Biryani = "Biryani";

    public static readonly string[] DishFamilies = [BananaChips, Biryani];

    private static readonly Dictionary<string, string> Names = Build();

    public static IReadOnlyCollection<string> KnownAttributes => Names.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    public static string? Canonical(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string key = Normalize(raw);
        if (Names.TryGetValue(key, out string? mapped))
            return mapped;

        foreach (var pair in Names)
        {
            if (string.Equals(pair.Value, raw.Trim(), StringComparison.OrdinalIgnoreCase))
                return pair.Value;
        }

        return null;
    }

    public static bool Mentions(string text, string canonical)
    {
        string hay = Normalize(text);
        foreach (var pair in Names)
        {
            if (!string.Equals(pair.Value, canonical, StringComparison.OrdinalIgnoreCase))
                continue;
            if (Regex.IsMatch(hay, $@"(?<![a-z0-9]){Regex.Escape(pair.Key)}(?![a-z0-9])"))
                return true;
        }

        return false;
    }

    public static bool Negates(string text, string canonical)
    {
        string hay = Normalize(text);
        foreach (var pair in Names)
        {
            if (!string.Equals(pair.Value, canonical, StringComparison.OrdinalIgnoreCase))
                continue;

            string pattern = $@"\b(?:no|not|without|free of|free from|does not contain|doesn't contain)\s+(?:(?:the|any)\s+)?{Regex.Escape(pair.Key)}\b";
            if (Regex.IsMatch(hay, pattern))
                return true;
        }

        return false;
    }

    public static string? Kind(string canonical)
    {
        if (Places.Contains(canonical)) return "place";
        if (Textures.Contains(canonical)) return "texture";
        if (Flavors.Contains(canonical)) return "flavor";
        if (Ingredients.Contains(canonical)) return "ingredient";
        if (Methods.Contains(canonical)) return "method";
        return null;
    }

    public static bool IsKnownToken(string token)
    {
        string normalized = Normalize(token);
        return Names.ContainsKey(normalized) || Names.Keys.Any(alias =>
            alias.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains(normalized, StringComparer.OrdinalIgnoreCase));
    }

    public static IEnumerable<string> DistinctNames =>
        Names.Values.Distinct(StringComparer.OrdinalIgnoreCase);

    public static List<string> CanonicalList(IEnumerable<string>? values)
    {
        var list = new List<string>();
        if (values is null)
            return list;

        foreach (string value in values)
        {
            string? name = Canonical(value);
            if (name is null || list.Contains(name, StringComparer.OrdinalIgnoreCase))
                continue;
            list.Add(name);
        }

        return list;
    }

    /// <summary>Positive requests whose opposite on the variant is a contradiction.</summary>
    private static readonly HashSet<string> Places = new(StringComparer.OrdinalIgnoreCase)
        { "Kerala", "Bengaluru", "Hyderabad", "Ambur", "Dindigul" };

    private static readonly HashSet<string> Textures = new(StringComparer.OrdinalIgnoreCase)
        { "Thin and crisp", "Sticky-crunchy", "Separate-grained", "Slightly saucy", "Firm and separate" };

    private static readonly HashSet<string> Flavors = new(StringComparer.OrdinalIgnoreCase)
        { "Salty", "Coconut-oil aroma", "Sweet", "Jaggery sweetness", "Pepper-forward", "Mildly spiced", "Rich and aromatic", "Tangy" };

    private static readonly HashSet<string> Ingredients = new(StringComparer.OrdinalIgnoreCase)
        { "Raw banana", "Ripe banana", "Coconut oil", "Salt", "Jaggery", "Seeraga samba rice", "Basmati rice", "Black pepper", "Saffron", "Curd" };

    private static readonly HashSet<string> Methods = new(StringComparer.OrdinalIgnoreCase)
        { "Thin-sliced frying", "Jaggery coating", "Dum cooking", "Pressure cooking", "Curd marination" };

    public static readonly (string Requested, string Opposite)[] Opposites =
    [
        ("Seeraga samba rice", "Basmati rice"),
        ("Basmati rice", "Seeraga samba rice")
    ];

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Add(string canonical, params string[] aliases)
        {
            map[Normalize(canonical)] = canonical;
            foreach (string alias in aliases)
                map[Normalize(alias)] = canonical;
        }

        Add("Kerala", "kerala");
        Add("Bengaluru", "bangalore", "bengaluru-style", "bangalore-style");
        Add("Hyderabad", "hyderabadi");
        Add("Ambur");
        Add("Dindigul");

        Add("Thin and crisp", "thin", "crisp", "thin and crispy", "crispy");
        Add("Sticky-crunchy", "sticky", "sticky crunchy");
        Add("Separate-grained", "separate grained", "separate grains");
        Add("Slightly saucy", "saucy");
        Add("Firm and separate");

        Add("Salty", "salted", "lightly salted");
        Add("Coconut-oil aroma", "coconut", "coconut oil", "coconut-oil", "coconut oil aroma");
        Add("Sweet", "sweetness");
        Add("Jaggery sweetness", "jaggery", "festive", "sharkkara");
        Add("Pepper-forward", "pepper", "peppery");
        Add("Mildly spiced", "mild", "mild spice");
        Add("Rich and aromatic", "aromatic", "fragrant");
        Add("Tangy", "sour");

        Add("Raw banana", "nendran", "raw nendran");
        Add("Ripe banana");
        Add("Coconut oil");
        Add("Salt");
        Add("Jaggery");
        Add("Seeraga samba rice", "seeraga", "seeraga samba", "short-grain", "short grain", "short-grain rice", "short grain rice");
        Add("Basmati rice", "basmati", "long-grain", "long grain", "long-grain rice");
        Add("Black pepper");
        Add("Saffron");
        Add("Curd");

        Add("Thin-sliced frying", "fried", "frying");
        Add("Jaggery coating");
        Add("Dum cooking", "dum");
        Add("Pressure cooking", "pressure", "pressure-cooked");
        Add("Curd marination");

        return map;
    }

    private static string Normalize(string value) =>
        string.Join(' ', value.Trim().ToLowerInvariant().Split([' ', '-', '_'], StringSplitOptions.RemoveEmptyEntries));
}
