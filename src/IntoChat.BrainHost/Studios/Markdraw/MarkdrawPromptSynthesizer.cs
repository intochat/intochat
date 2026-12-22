using System.Text.RegularExpressions;

namespace IntoChat.Markdraw;

internal static partial class MarkdrawPromptSynthesizer
{
    public static List<string> SynthesizeDslFromPrompt(string prompt, IReadOnlyList<MarkdrawElementSummary> existing)
    {
        var trimmed = prompt.Trim();
        var results = trimmed.Split('\n').Where(l => MarkdrawDslParser.TryParseDslLine(l, existing.Count + 1) is not null).Select(l => l.Trim()).ToList();
        if (results.Count > 0) { return results; }
        AppendPromptNodesAndArrows(results, ExtractPromptLabels(trimmed), ResolvePromptShapeKind(trimmed), existing);
        return results;
    }

    private static void AppendPromptNodesAndArrows(
        List<string> results, List<string> labels, string shapeKind, IReadOnlyList<MarkdrawElementSummary> existing)
    {
        var shapes = existing.Where(e => e.Kind is not ("arrow" or "line" or "frame")).ToList();
        var baseIndex = shapes.Count;
        var previousId = shapes.LastOrDefault()?.Id;
        foreach (var label in labels)
        {
            var id = MarkdrawDslParser.SlugId(label);
            if (existing.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase) || e.Label.Contains(label, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                previousId = match.Id;
                continue;
            }
            var (x, y) = (80 + baseIndex % 3 * 280, 110 + baseIndex / 3 * 145);
            baseIndex++;
            results.Add($"{shapeKind} \"{label}\" id={id} at {x},{y} size 220x80 fill=#064e3b color=#10b981 rounded=10");
            if (!string.IsNullOrWhiteSpace(previousId) && !string.Equals(previousId, id, StringComparison.OrdinalIgnoreCase))
            {
                results.Add($"arrow {previousId} -> {id} \"Co-drawn\" color=#34d399");
            }
            previousId = id;
        }
    }

    public static IEnumerable<string> ExtractRemovalsFromPrompt(string prompt)
    {
        var match = RemoveNodeRegex().Match(prompt);
        if (!match.Success) { yield break; }
        var target = match.Groups["id"].Value.Trim(' ', '"', '\'', '.', ',');
        if (!string.IsNullOrWhiteSpace(target))
        {
            yield return MarkdrawDslParser.SlugId(target);
            yield return target;
        }
    }

    private static List<string> ExtractPromptLabels(string trimmed)
    {
        var quoted = QuotedLabelRegex().Matches(trimmed)
            .Select(m => m.Groups[1].Value.Trim())
            .Where(s => s.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (quoted.Count == 0)
        {
            var cleaned = PromptLeadVerbRegex().Replace(trimmed, string.Empty).Trim();
            quoted.AddRange(PromptJoinerRegex().Split(cleaned)
                .Select(p => PromptNoiseWordRegex().Replace(p, string.Empty).Trim(' ', '.', ',', '"', '\''))
                .Where(p => p.Length >= 2)
                .Take(4));
        }
        if (quoted.Count == 0) { quoted.Add("Ino Co-Drawn Node"); }
        return quoted;
    }

    private static string ResolvePromptShapeKind(string trimmed)
        => trimmed.Contains("diamond", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("decision", StringComparison.OrdinalIgnoreCase)
            ? "diamond"
            : trimmed.Contains("ellipse", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("circle", StringComparison.OrdinalIgnoreCase)
                ? "ellipse"
                : "rect";

    [GeneratedRegex(@"""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex QuotedLabelRegex();

    [GeneratedRegex(@"\b(?:remove|delete|drop)\s+(?:node|box|shape|element)?\s*(?<id>[a-zA-Z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RemoveNodeRegex();

    [GeneratedRegex(@"^(?:please\s+)?(?:in\s+markdraw\s+|on\s+the\s+canvas\s+)?(?:add|draw|sketch|create|diagram|connect|patch|put)\s+(?:a\s+|an\s+|the\s+)?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PromptLeadVerbRegex();

    [GeneratedRegex(@"\s+(?:and|connected\s+to|->|to|with)\s+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PromptJoinerRegex();

    [GeneratedRegex(@"\b(?:node|box|shape|rect|rectangle|ellipse|diamond|on\s+canvas|in\s+markdraw)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PromptNoiseWordRegex();
}
