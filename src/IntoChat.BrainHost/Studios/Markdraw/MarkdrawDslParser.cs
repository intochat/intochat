using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace IntoChat.Markdraw;

internal static partial class MarkdrawDslParser
{
    public static MarkdrawElementSummary[] ParseSceneElements(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) { return []; }
        var trimmed = content.Trim();
        if (trimmed.StartsWith('{') && trimmed.Contains("\"elements\"", StringComparison.Ordinal))
        {
            return MarkdrawExcalidrawCodec.ParseExcalidrawJsonElements(trimmed);
        }

        var (_, bodyLines, _) = SplitMarkdrawBlock(trimmed);
        var elements = new List<MarkdrawElementSummary>();
        for (var i = 0; i < bodyLines.Count; i++)
        {
            if (TryParseDslLine(bodyLines[i], i + 1) is { } element) { elements.Add(element); }
        }
        return [.. elements];
    }

    public static (string Header, List<string> BodyLines, string Footer) SplitMarkdrawBlock(string content)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var fenceStart = normalized.IndexOf("```markdraw", StringComparison.OrdinalIgnoreCase);
        if (fenceStart < 0)
        {
            var rawLines = normalized.Split('\n').Select(l => l.TrimEnd()).Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#')).ToList();
            return ("# Markdraw Canvas", rawLines, string.Empty);
        }

        var header = normalized[..fenceStart].TrimEnd();
        var afterStart = normalized.IndexOf('\n', fenceStart);
        if (afterStart < 0) { return (header, [], string.Empty); }

        var fenceEnd = normalized.IndexOf("```", afterStart + 1, StringComparison.Ordinal);
        var blockBody = fenceEnd >= 0 ? normalized[(afterStart + 1)..fenceEnd] : normalized[(afterStart + 1)..];
        var footer = fenceEnd >= 0 && fenceEnd + 3 < normalized.Length ? normalized[(fenceEnd + 3)..].Trim() : string.Empty;
        var lines = blockBody.Split('\n').Select(l => l.TrimEnd()).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        return (header, lines, footer);
    }

    public static MarkdrawElementSummary? TryParseDslLine(string rawLine, int fallbackIndex)
    {
        var line = rawLine.Trim();
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || line.StartsWith('@') || line.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        var firstSpace = line.IndexOf(' ');
        var keyword = (firstSpace > 0 ? line[..firstSpace] : line).Trim().ToLowerInvariant();
        if (keyword is "arrow" or "line") { return ParseConnectorLine(line, keyword); }
        if (keyword is "freedraw")
        {
            return new MarkdrawElementSummary(
                MatchTokenValue(line, "id") ?? $"freedraw-{fallbackIndex}",
                "freedraw",
                "User Freehand Stroke",
                0, 0, 120, 60,
                Color: MatchTokenValue(line, "color") ?? "#f59e0b");
        }

        return ParseShapeLine(line, keyword, fallbackIndex);
    }

    private static MarkdrawElementSummary? ParseConnectorLine(string line, string keyword)
    {
        string? fromId = null;
        string? toId = null;
        string label;
        var arrowMatch = ArrowLineRegex().Match(line);
        if (arrowMatch.Success)
        {
            fromId = StripEndpointSuffix(arrowMatch.Groups["from"].Value);
            toId = StripEndpointSuffix(arrowMatch.Groups["to"].Value);
            label = arrowMatch.Groups["label"].Success ? arrowMatch.Groups["label"].Value : (ExtractStandaloneQuotedLabel(line) ?? string.Empty);
        }
        else
        {
            var fromToMatch = ArrowFromToRegex().Match(line);
            if (fromToMatch.Success)
            {
                fromId = StripEndpointSuffix(fromToMatch.Groups["from"].Value);
                toId = StripEndpointSuffix(fromToMatch.Groups["to"].Value);
            }
            label = ExtractStandaloneQuotedLabel(line) ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(fromId) || string.IsNullOrWhiteSpace(toId)) { return null; }
        var color = MatchTokenValue(line, "color") ?? "#10b981";
        var explicitId = MatchTokenValue(line, "id") ?? $"{keyword}-{SlugId(fromId)}-{SlugId(toId)}";
        return new MarkdrawElementSummary(explicitId, keyword, label, 0, 0, 0, 0, fromId, toId, color);
    }

    private static MarkdrawElementSummary? ParseShapeLine(string line, string keyword, int fallbackIndex)
    {
        if (keyword is not ("rect" or "rectangle" or "ellipse" or "circle" or "diamond" or "frame" or "text" or "note"))
        {
            return null;
        }

        var kind = keyword switch { "rectangle" => "rect", "circle" => "ellipse", _ => keyword };
        var id = MatchTokenValue(line, "id");
        var shapeLabel = ExtractStandaloneQuotedLabel(line) ?? id ?? $"{kind}-{fallbackIndex}";
        id ??= $"{kind}-{SlugId(shapeLabel)}";
        var (x, y) = ParsePair(MatchTokenValue(line, "at"), ',', 80 + fallbackIndex % 3 * 260, 110 + fallbackIndex / 3 * 140);
        var sizeRaw = MatchTokenValue(line, "size") ?? MatchBareDimensions(line);
        var (w, h) = ParsePair(sizeRaw, 'x', kind == "frame" ? 840 : 210, kind == "frame" ? 400 : 80);
        var strokeColor = MatchTokenValue(line, "color") ?? MatchTokenValue(line, "fill") ?? "#10b981";
        return new MarkdrawElementSummary(id, kind, shapeLabel, x, y, w, h, Color: strokeColor);
    }

    public static List<string> SynthesizeDslFromPrompt(string prompt, IReadOnlyList<MarkdrawElementSummary> existing)
        => MarkdrawPromptSynthesizer.SynthesizeDslFromPrompt(prompt, existing);

    public static IEnumerable<string> ExtractRemovalsFromPrompt(string prompt)
        => MarkdrawPromptSynthesizer.ExtractRemovalsFromPrompt(prompt);

    public static string SlugId(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) { return "node"; }
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); }
            else if (sb.Length > 0 && sb[^1] != '-') { sb.Append('-'); }
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length > 0 ? slug : "node";
    }

    private static string? MatchTokenValue(string line, string key)
    {
        var match = key switch
        {
            "at" => AtTokenRegex().Match(line),
            "size" => SizeTokenRegex().Match(line),
            "id" => IdTokenRegex().Match(line),
            "color" => ColorTokenRegex().Match(line),
            "fill" => FillTokenRegex().Match(line),
            _ => MatchKeyEqualsSpan(line, key),
        };
        return match is not null && match.Success ? match.Groups["val"].Value.Trim('"', '\'') : null;
    }

    private static Match? MatchKeyEqualsSpan(string line, string key)
    {
        foreach (Match m in GenericKeyTokenRegex().Matches(line))
        {
            if (string.Equals(m.Groups["key"].Value, key, StringComparison.OrdinalIgnoreCase)) { return m; }
        }
        return null;
    }

    private static string StripEndpointSuffix(string raw)
    {
        var trimmed = raw.Trim();
        var atIdx = trimmed.IndexOf('@');
        return atIdx > 0 ? trimmed[..atIdx] : trimmed;
    }

    private static string? ExtractStandaloneQuotedLabel(string line)
    {
        var stripped = NamedQuotedTokenRegex().Replace(line, " ");
        var match = QuotedLabelRegex().Match(stripped);
        return match.Success ? match.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal) : null;
    }

    private static string? MatchBareDimensions(string line)
        => BareDimensionsRegex().Match(line) is { Success: true } m ? m.Groups["dims"].Value : null;

    private static (int First, int Second) ParsePair(string? raw, char separator, int defaultFirst, int defaultSecond)
    {
        if (!string.IsNullOrWhiteSpace(raw)
            && raw.Split(separator, StringSplitOptions.TrimEntries) is [var p0, var p1]
            && double.TryParse(p0, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(p1, NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
        {
            return ((int)Math.Round(a), (int)Math.Round(b));
        }
        return (defaultFirst, defaultSecond);
    }

    [GeneratedRegex(@"^arrow\s+(?<from>[^\s]+)\s*->\s*(?<to>[^\s]+)(?:\s+""(?<label>[^""]*)"")?", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ArrowLineRegex();

    [GeneratedRegex(@"\bfrom\s+(?<from>[^\s""]+).*?\bto\s+(?<to>[^\s""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ArrowFromToRegex();

    [GeneratedRegex(@"[A-Za-z0-9_\-]+=""(?:\\.|[^""])*""", RegexOptions.Compiled)]
    private static partial Regex NamedQuotedTokenRegex();

    [GeneratedRegex(@"(?:^|\s)(?<dims>\d+(?:\.\d+)?x\d+(?:\.\d+)?)(?:\s|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex BareDimensionsRegex();

    [GeneratedRegex(@"""([^""]+)""", RegexOptions.Compiled)]
    private static partial Regex QuotedLabelRegex();

    [GeneratedRegex(@"\bat(?:=|\s+)(?<val>[^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AtTokenRegex();

    [GeneratedRegex(@"\bsize(?:=|\s+)(?<val>[^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SizeTokenRegex();

    [GeneratedRegex(@"\bid=(?<val>[^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex IdTokenRegex();

    [GeneratedRegex(@"\bcolor=(?<val>[^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ColorTokenRegex();

    [GeneratedRegex(@"\bfill=(?<val>[^\s]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex FillTokenRegex();

    [GeneratedRegex(@"\b(?<key>[A-Za-z0-9_\-]+)=(?<val>[^\s]+)", RegexOptions.Compiled)]
    private static partial Regex GenericKeyTokenRegex();
}
