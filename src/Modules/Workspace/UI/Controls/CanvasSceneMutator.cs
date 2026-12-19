using System.Globalization;
using System.Text.RegularExpressions;
using DigitalBrain.UI;

namespace IntoChat.OS.Modules.UI.Controls;

internal static partial class CanvasSceneMutator
{
    private static readonly Lazy<CanvasPalette> Palette = new(CanvasPalette.Load);

    public static (IReadOnlyList<CanvasElement> Elements, IReadOnlyList<CanvasEdge> Edges) ParseMarkdrawDsl(string markdraw)
    {
        var elements = new List<CanvasElement>();
        var edges = new List<CanvasEdge>();
        var edgeIdx = 0;
        var inFrontmatter = false;
        var lineIndex = 0;

        foreach (var line in ExtractSketchLines(markdraw))
        {
            if (line == "---") { inFrontmatter = !inFrontmatter; continue; }
            if (inFrontmatter || IsIgnoredLine(line)) { continue; }
            lineIndex++;
            var firstSpace = line.IndexOf(' ');
            var keyword = (firstSpace > 0 ? line[..firstSpace] : line).Trim().ToLowerInvariant();
            if (keyword is "arrow" or "line")
            {
                TryAddEdge(line, keyword != "line", edges, ref edgeIdx);
            }
            else if (IsShapeKeyword(keyword))
            {
                elements.Add(BuildShapeElement(line, keyword, lineIndex));
            }
        }

        return (elements, edges);
    }

    public static CanvasShape ParseShape(string raw) => (raw ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "rect" or "rectangle" => CanvasShape.Rect,
        "diamond" => CanvasShape.Diamond,
        "ellipse" or "circle" => CanvasShape.Ellipse,
        "frame" or "subgraph" => CanvasShape.Frame,
        "text" => CanvasShape.Text,
        "note" => CanvasShape.Note,
        "freedraw" => CanvasShape.Freedraw,
        _ when Enum.TryParse<CanvasShape>(raw, ignoreCase: true, out var parsed) => parsed,
        _ => throw new ArgumentException($"Unsupported canvas shape '{raw}'.", nameof(raw)),
    };

    public static string DefaultColorFor(CanvasShape shape)
    {
        var colors = Palette.Value.DefaultColors;
        return colors.GetValueOrDefault(shape.ToString()) ?? colors.GetValueOrDefault("Default") ?? "#38bdf8";
    }

    private static IEnumerable<string> ExtractSketchLines(string markdraw)
    {
        var normalized = (markdraw ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        var fenceStart = normalized.IndexOf("```markdraw", StringComparison.OrdinalIgnoreCase);
        if (fenceStart < 0) { fenceStart = normalized.IndexOf("```sketch", StringComparison.OrdinalIgnoreCase); }
        if (fenceStart < 0)
        {
            return normalized.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }

        var afterStart = normalized.IndexOf('\n', fenceStart);
        if (afterStart < 0) { return []; }
        var fenceEnd = normalized.IndexOf("```", afterStart + 1, StringComparison.Ordinal);
        var blockBody = fenceEnd >= 0 ? normalized[(afterStart + 1)..fenceEnd] : normalized[(afterStart + 1)..];
        return blockBody.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool IsIgnoredLine(string line)
        => line.StartsWith('#') || line.StartsWith('@') || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("```", StringComparison.Ordinal);

    private static bool IsShapeKeyword(string keyword)
        => keyword is "rect" or "rectangle" or "diamond" or "ellipse" or "circle" or "frame" or "text" or "note" or "freedraw";

    private static void TryAddEdge(string line, bool directed, List<CanvasEdge> edges, ref int edgeIdx)
    {
        var (fromId, toId) = ExtractEdgeEndpoints(line);
        if (string.IsNullOrWhiteSpace(fromId) || string.IsNullOrWhiteSpace(toId)
            || IsCoordinateEndpoint(fromId) || IsCoordinateEndpoint(toId))
        {
            return;
        }

        edgeIdx++;
        var edgeId = MatchDslToken(line, "id") ?? $"edge-{edgeIdx}-{fromId}-{toId}";
        var label = ExtractFirstQuotedLabel(line);
        edges.Add(new CanvasEdge(edgeId, fromId, toId, string.IsNullOrEmpty(label) ? null : label, directed));
    }

    private static (string? FromId, string? ToId) ExtractEdgeEndpoints(string line)
    {
        var fromToMatch = MarkdrawArrowFromToRegex().Match(line);
        if (fromToMatch.Success)
        {
            return (StripEndpointAnchor(fromToMatch.Groups["from"].Value), StripEndpointAnchor(fromToMatch.Groups["to"].Value));
        }

        var legacyArrow = MarkdrawArrowLegacyRegex().Match(line);
        return legacyArrow.Success
            ? (StripEndpointAnchor(legacyArrow.Groups["from"].Value), StripEndpointAnchor(legacyArrow.Groups["to"].Value))
            : (null, null);
    }

    private static CanvasElement BuildShapeElement(string line, string keyword, int lineIndex)
    {
        var shape = ParseShape(keyword);
        var id = MatchDslToken(line, "id") ?? $"{keyword}-{lineIndex}";
        var label = ExtractFirstQuotedLabel(line) ?? (shape == CanvasShape.Freedraw ? "Freehand Stroke" : id);
        var (x, y) = ParseCoordPair(line, defaultX: 60 + lineIndex % 4 * 220, defaultY: 80 + lineIndex / 4 * 120);
        var (w, h) = ParseDimensionsPair(line, shape);
        var color = MatchDslToken(line, "color") ?? MatchDslToken(line, "fill") ?? DefaultColorFor(shape);
        return new CanvasElement(id, shape, label, x, y, Math.Max(1, w), Math.Max(1, h), NormalizeMarkdrawColor(color, shape));
    }

    private static string StripEndpointAnchor(string raw)
    {
        var trimmed = raw.Trim();
        var atIdx = trimmed.IndexOf('@');
        return atIdx > 0 ? trimmed[..atIdx] : trimmed;
    }

    private static bool IsCoordinateEndpoint(string endpoint)
    {
        var parts = endpoint.Split(',');
        return parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
    }

    private static string? MatchDslToken(string line, string name)
    {
        var quoted = Regex.Match(line, $@"(?:^|\s){Regex.Escape(name)}=""(?<val>(?:\\.|[^""])*)""", RegexOptions.IgnoreCase);
        if (quoted.Success) { return quoted.Groups["val"].Value.Replace("\\\"", "\"", StringComparison.Ordinal); }
        var unquoted = Regex.Match(line, $@"(?:^|\s){Regex.Escape(name)}=(?<val>[^\s]+)", RegexOptions.IgnoreCase);
        return unquoted.Success ? unquoted.Groups["val"].Value.Trim('"', '\'') : null;
    }

    private static string? ExtractFirstQuotedLabel(string line)
    {
        var stripped = NamedQuotedPropRegex().Replace(line, " ");
        var match = StandaloneQuotedStringRegex().Match(stripped);
        return match.Success ? match.Groups["label"].Value.Replace("\\\"", "\"", StringComparison.Ordinal) : null;
    }

    private static (double X, double Y) ParseCoordPair(string line, double defaultX, double defaultY)
    {
        var atMatch = MarkdrawAtCoordRegex().Match(line);
        if (atMatch.Success
            && double.TryParse(atMatch.Groups["x"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(atMatch.Groups["y"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
        {
            return (x, y);
        }

        var pointsMatch = MarkdrawFirstPointRegex().Match(line);
        if (pointsMatch.Success
            && double.TryParse(pointsMatch.Groups["x"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
            && double.TryParse(pointsMatch.Groups["y"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var py))
        {
            return (px, py);
        }

        return (defaultX, defaultY);
    }

    private static (double Width, double Height) ParseDimensionsPair(string line, CanvasShape shape)
    {
        var sizeMatch = MarkdrawSizePairRegex().Match(line);
        if (sizeMatch.Success
            && double.TryParse(sizeMatch.Groups["w"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var w)
            && double.TryParse(sizeMatch.Groups["h"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var h))
        {
            return (w, h);
        }

        var sizes = Palette.Value.DefaultSizes;
        return sizes.TryGetValue(shape.ToString(), out var size) ? size : sizes["Default"];
    }

    private static string NormalizeMarkdrawColor(string raw, CanvasShape shape)
    {
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(raw, "transparent", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultColorFor(shape);
        }

        if (raw.StartsWith('#')) { return raw; }
        return Palette.Value.NamedColors.GetValueOrDefault(raw.Trim().ToLowerInvariant()) ?? DefaultColorFor(shape);
    }

    [GeneratedRegex(@"[A-Za-z0-9_\-]+=""(?:\\.|[^""])*""", RegexOptions.Compiled)]
    private static partial Regex NamedQuotedPropRegex();

    [GeneratedRegex(@"""(?<label>(?:\\.|[^""])*)""", RegexOptions.Compiled)]
    private static partial Regex StandaloneQuotedStringRegex();

    [GeneratedRegex(@"\bat(?:=|\s+)(?<x>-?\d+(?:\.\d+)?)\s*,\s*(?<y>-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawAtCoordRegex();

    [GeneratedRegex(@"points=\[\s*(?<x>-?\d+(?:\.\d+)?)\s*,\s*(?<y>-?\d+(?:\.\d+)?)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawFirstPointRegex();

    [GeneratedRegex(@"(?:\bsize(?:=|\s+)|\s)(?<w>\d+(?:\.\d+)?)x(?<h>\d+(?:\.\d+)?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawSizePairRegex();

    [GeneratedRegex(@"\bfrom\s+(?<from>[^\s""]+).*?\bto\s+(?<to>[^\s""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawArrowFromToRegex();

    [GeneratedRegex(@"^(?:arrow|line)\s+(?<from>[^\s""\->]+)\s*->\s*(?<to>[^\s""]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex MarkdrawArrowLegacyRegex();
}
