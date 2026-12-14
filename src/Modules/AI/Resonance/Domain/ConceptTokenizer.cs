using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Pure domain tokenizer &amp; inhibitory-intent recognizer mapping utterances into Graph B <c>concept:*</c> and <c>tool:*</c> node IDs.
/// </summary>
internal static class ConceptTokenizer
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "that", "this", "from", "into", "please", "right", "now",
        "can", "you", "could", "would", "should", "what", "when", "where", "which", "does",
        "our", "your", "their", "have", "has", "had", "will", "just", "all", "any", "are", "was",
    };

    public static string[] ExtractKeywords(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var list = new List<string>();
        var sb = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch) || ch is '_' or '-')
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0)
            {
                FlushToken(sb, list);
            }
        }

        if (sb.Length > 0)
        {
            FlushToken(sb, list);
        }

        return [.. list.Distinct(StringComparer.OrdinalIgnoreCase)];

        static void FlushToken(StringBuilder b, List<string> acc)
        {
            var tok = b.ToString().Trim('-', '_');
            b.Clear();
            if (tok.Length >= 3 && !StopWords.Contains(tok))
            {
                if (tok.Length > 5 && tok.EndsWith("days", StringComparison.Ordinal))
                {
                    acc.Add(tok[..^1]);
                }

                acc.Add(tok);
            }
        }
    }

    public static List<string> ExtractConceptAndToolNodeIds(
        string utterance,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls)
    {
        var list = new List<string>(16);
        foreach (var kw in ExtractKeywords(utterance).Take(10))
        {
            list.Add($"concept:{kw}");
        }

        foreach (var tc in toolCalls)
        {
            list.Add($"tool:{tc.ToolName}");
        }

        return [.. list.Distinct(StringComparer.Ordinal)];
    }

    public static List<(string NodeId, float Activation)> ExtractSalientSeeds(
        ResonanceArena arena,
        IReadOnlyList<(string[] TriggerConcepts, string[] InhibitedRules, string RawText)> overrides,
        string utterance)
    {
        var seeds = new List<(string, float)>();
        var overrideTriggerSet = overrides
            .SelectMany(static ov => ov.TriggerConcepts)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var kw in ExtractKeywords(utterance))
        {
            var cid = $"concept:{kw}";
            if (arena.TryGetNodeSlot(cid, out _))
            {
                seeds.Add((cid, overrideTriggerSet.Contains(cid) ? 1.0f : 0.88f));
            }
        }

        return seeds;
    }

    public static bool IsExplicitUserOverride(string? utterance)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return false;
        }

        var lower = utterance.ToLowerInvariant();
        return lower.Contains("override previous", StringComparison.Ordinal)
            || lower.Contains("override rule", StringComparison.Ordinal)
            || (lower.Contains("never ", StringComparison.Ordinal) && lower.Contains("override", StringComparison.Ordinal))
            || lower.StartsWith("override:", StringComparison.Ordinal)
            || lower.Contains("forget previous rule", StringComparison.Ordinal)
            || lower.Contains("отмени старое правило", StringComparison.Ordinal);
    }

    public static bool IsGenericOverrideVerb(string token)
        => token is "override" or "previous" or "rule" or "never" or "forget" or "stop" or "cancel"
            or "deploy" or "push" or "release" or "ship" or "run" or "execute";
}
