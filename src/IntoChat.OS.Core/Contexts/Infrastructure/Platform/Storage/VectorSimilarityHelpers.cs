using System.Numerics.Tensors;
using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Host.Storage;

/// <summary>
/// Shared AOT-safe SIMD cosine similarity and bilingual Unicode lexical scoring helpers
/// used across <see cref="SlabBrainVectorStore"/> and <c>LocalHybridVectorMemoryIndex</c>.
/// </summary>
internal static class VectorSimilarityHelpers
{
    public static float CosineSimilarity(ReadOnlySpan<float> left, ReadOnlySpan<float> right)
    {
        if (left.Length != right.Length)
        {
            throw new InvalidOperationException($"VectorTag Dimensions mismatch: {left.Length} vs {right.Length}.");
        }

        return left.IsEmpty ? 0f : TensorPrimitives.CosineSimilarity(left, right);
    }

    public static double PositiveCosineSimilarity(ReadOnlySpan<float> query, ReadOnlySpan<float> candidate)
    {
        if (query.IsEmpty || candidate.IsEmpty)
        {
            return 0.0;
        }

        var sim = candidate.Length == query.Length
            ? TensorPrimitives.CosineSimilarity(query, candidate)
            : TensorPrimitives.CosineSimilarity(query, ProcrustesCompassAligner.ProjectOrthogonalDeterministic(candidate, query.Length));
        return !float.IsNaN(sim) && sim > 0f ? sim : 0.0;
    }

    public static HashSet<string> TokenizeBilingual(string? text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return tokens;
        }

        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                if (sb.Length >= 2)
                {
                    tokens.Add(sb.ToString());
                }

                sb.Clear();
            }
        }

        if (sb.Length >= 2)
        {
            tokens.Add(sb.ToString());
        }

        return tokens;
    }

    public static bool HasTitleOverlap(HashSet<string> queryTokens, string title)
    {
        if (string.IsNullOrWhiteSpace(title) || queryTokens.Count == 0)
        {
            return false;
        }

        foreach (var qt in queryTokens)
        {
            if (title.Contains(qt, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static double ScoreLexicalOverlap(HashSet<string> queryTokens, string title, string text, double emptyQueryScore = 1.0)
    {
        if (queryTokens.Count == 0)
        {
            return emptyQueryScore;
        }

        var docTokens = TokenizeBilingual($"{title} {text}");
        if (docTokens.Count == 0)
        {
            return 0.0;
        }

        var matched = 0;
        foreach (var qt in queryTokens)
        {
            if (docTokens.Contains(qt) || docTokens.Any(dt => dt.StartsWith(qt, StringComparison.OrdinalIgnoreCase)))
            {
                matched++;
            }
        }

        return matched == 0 ? 0.0 : (double)matched / queryTokens.Count;
    }
}
