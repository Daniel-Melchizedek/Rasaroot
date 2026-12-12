using System.Text;

namespace RasaRoot.Data;

/// <summary>
/// Deterministic 1536-dimensional embedding used when Azure OpenAI is not configured.
/// The same text always maps to the same vector, so vector SEARCH still runs offline.
/// </summary>
public static class HashTextEmbedder
{
    public const int Dimensions = 1536;

    public static float[] Embed(string text)
    {
        var vector = new float[Dimensions];
        if (string.IsNullOrWhiteSpace(text))
        {
            vector[0] = 1f;
            return vector;
        }

        foreach (string token in Tokenize(text))
        {
            uint hash = Fnv1a(token);
            int bucket = (int)(hash % Dimensions);
            float sign = (hash & 1) == 0 ? 1f : -1f;
            vector[bucket] += sign;
            vector[(bucket + 1) % Dimensions] += sign * 0.5f;
        }

        double norm = 0;
        for (int i = 0; i < vector.Length; i++)
            norm += vector[i] * vector[i];
        norm = Math.Sqrt(norm);
        if (norm < 1e-9)
        {
            vector[0] = 1f;
            return vector;
        }

        float scale = (float)norm;
        for (int i = 0; i < vector.Length; i++)
            vector[i] /= scale;
        return vector;
    }

    private static IEnumerable<string> Tokenize(string text)
    {
        var current = new StringBuilder();
        foreach (char c in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                current.Append(c);
                continue;
            }

            if (current.Length > 1)
                yield return current.ToString();
            current.Clear();
        }

        if (current.Length > 1)
            yield return current.ToString();
    }

    private static uint Fnv1a(string value)
    {
        uint hash = 2166136261;
        foreach (char c in value)
        {
            hash ^= c;
            hash *= 16777619;
        }

        return hash;
    }
}
