using System.Text;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// Language-agnostic structural &amp; CAS sub-knot extractor.
/// Zero hardcoded stop-words, zero plural hacks, and zero hardcoded natural-language override phrases:
/// noisy high-degree hubs are suppressed naturally by Laplacian degree attenuation inside <see cref="ResonanceArena"/>.
/// </summary>
internal static class ConceptTokenizer
{
    public static string[] ExtractStructuralTokens(string? text)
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
            if (tok.Length >= 3)
            {
                acc.Add(tok);
            }
        }
    }

    public static List<string> ExtractKnotAndToolIds(
        string utterance,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls)
    {
        var list = new List<string>(16);
        foreach (var tok in ExtractStructuralTokens(utterance).Take(12))
        {
            list.Add($"knot:{tok}");
        }

        foreach (var tc in toolCalls)
        {
            if (!string.IsNullOrWhiteSpace(tc.ToolName))
            {
                list.Add($"tool:{tc.ToolName}");
            }
        }

        return [.. list.Distinct(StringComparer.Ordinal)];
    }

    public static List<(string KnotId, float Activation)> ExtractSalientSeeds(
        ResonanceArena arena,
        IReadOnlyList<(string[] TriggerKnots, string[] InhibitedRules, string RawText)> overrides,
        string utterance)
    {
        var seeds = new List<(string, float)>();
        var overrideTriggerSet = overrides
            .SelectMany(static ov => ov.TriggerKnots)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var tok in ExtractStructuralTokens(utterance))
        {
            var kid = $"knot:{tok}";
            if (arena.TryGetKnotSlot(kid, out _))
            {
                seeds.Add((kid, overrideTriggerSet.Contains(kid) ? 1.0f : 0.96f));
            }

            var cid = $"concept:{tok}";
            if (arena.TryGetKnotSlot(cid, out _))
            {
                seeds.Add((cid, overrideTriggerSet.Contains(cid) ? 1.0f : 0.96f));
            }
        }

        return seeds;
    }
}
