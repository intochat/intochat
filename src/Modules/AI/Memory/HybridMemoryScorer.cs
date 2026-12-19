using System.Numerics.Tensors;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class HybridMemoryScorer
{
    public static string[] Tokenize(string text)
        => text.Split([' ', '\t', '\r', '\n', ',', '.', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']', '{', '}', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static w => w.Length >= 2)
            .Select(static w => w.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    public static double Cosine(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        var dot = TensorPrimitives.Dot(a, b);
        return float.IsNaN(dot) ? 0.0 : Math.Clamp(dot, 0.0, 1.0);
    }

    public static double CosineSimilarity(float[]? a, float[]? b)
    {
        if (a is null || b is null || a.Length == 0 || a.Length != b.Length)
        {
            return 0;
        }

        var sim = TensorPrimitives.CosineSimilarity(a, b);
        return float.IsNaN(sim) ? 0.0 : sim;
    }

    public static double LexicalScore(string document, string[] queryTerms)
    {
        if (queryTerms.Length == 0 || string.IsNullOrWhiteSpace(document))
        {
            return 0;
        }

        var matched = 0;
        foreach (var term in queryTerms)
        {
            if (document.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                matched++;
            }
        }

        return (double)matched / queryTerms.Length;
    }

    public static bool ScopeMatches(string noteScope, string? activeScope)
    {
        if (string.IsNullOrWhiteSpace(noteScope)
            || string.Equals(noteScope, "owner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(noteScope, "global", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(activeScope)
            && string.Equals(noteScope, activeScope.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
