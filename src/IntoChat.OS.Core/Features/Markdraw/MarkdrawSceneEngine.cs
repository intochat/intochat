using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using IntoChat.Markdraw.Screens;
using IntoChat.OS.Host.Primitives;

namespace IntoChat.Markdraw;

public static partial class MarkdrawSceneEngine
{
    public static string StoredPath(string? raw, string fallback, string extension)
    {
        var text = (raw ?? string.Empty).Trim().Trim('"', '\'', '`').Replace('\\', '/');
        if (text.StartsWith("/work/", StringComparison.OrdinalIgnoreCase)) { text = text["/work/".Length..]; }
        if (!SafeRelativePath.TryParse(text.TrimStart('/'), out var safe) || safe.Value.Length == 0) { return fallback; }
        var clean = safe.Value;
        if (!Path.HasExtension(clean)) { clean += extension; }
        return $"/work/{clean}";
    }

    public static (string MergedContent, string Summary) ApplyCoDrawingPatch(
        string currentContent,
        string? prompt,
        string? explicitDsl,
        string? removeIdsCsv)
    {
        var baseContent = string.IsNullOrWhiteSpace(currentContent) ? MarkdrawApp.DefaultArchitectureScene : currentContent;
        var (header, bodyLines, footer) = SplitMarkdrawBlock(baseContent);

        var removedIds = new HashSet<string>(
            (removeIdsCsv ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(prompt))
        {
            foreach (var removeId in ExtractRemovalsFromPrompt(prompt)) { removedIds.Add(removeId); }
        }

        var existingElements = ParseSceneElements(baseContent);
        var dslToMerge = new List<string>();
        if (!string.IsNullOrWhiteSpace(explicitDsl))
        {
            dslToMerge.AddRange(explicitDsl.Replace("\\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith("```", StringComparison.Ordinal)));
        }

        if (dslToMerge.Count == 0 && !string.IsNullOrWhiteSpace(prompt))
        {
            dslToMerge.AddRange(SynthesizeDslFromPrompt(prompt, existingElements));
        }

        var keptLines = new List<string>();
        var lineIndexById = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in bodyLines)
        {
            if (TryParseDslLine(line, keptLines.Count) is { } parsed)
            {
                if (removedIds.Contains(parsed.Id)
                    || (!string.IsNullOrWhiteSpace(parsed.FromId) && removedIds.Contains(parsed.FromId))
                    || (!string.IsNullOrWhiteSpace(parsed.ToId) && removedIds.Contains(parsed.ToId)))
                {
                    continue;
                }
                lineIndexById[parsed.Id] = keptLines.Count;
            }
            keptLines.Add(line);
        }

        var (addedCount, updatedCount) = (0, 0);
        foreach (var newLine in dslToMerge)
        {
            var parsed = TryParseDslLine(newLine, keptLines.Count + addedCount);
            if (parsed is not null && lineIndexById.TryGetValue(parsed.Id, out var existingIdx))
            {
                keptLines[existingIdx] = newLine;
                updatedCount++;
            }
            else
            {
                if (parsed is not null) { lineIndexById[parsed.Id] = keptLines.Count; }
                keptLines.Add(newLine);
                addedCount++;
            }
        }

        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(header)) { builder.AppendLine(header.TrimEnd()).AppendLine(); }
        builder.AppendLine("```markdraw");
        foreach (var line in keptLines) { builder.AppendLine(line); }
        builder.AppendLine("```");
        if (!string.IsNullOrWhiteSpace(footer)) { builder.AppendLine().AppendLine(footer.Trim()); }

        var summaryParts = new List<string>();
        if (addedCount > 0) { summaryParts.Add($"added {addedCount} element(s)"); }
        if (updatedCount > 0) { summaryParts.Add($"updated {updatedCount} element(s)"); }
        if (removedIds.Count > 0) { summaryParts.Add($"removed {removedIds.Count} element(s)"); }
        if (summaryParts.Count == 0) { summaryParts.Add("inspected canvas"); }

        return (builder.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd(), $"Co-drawing patch ({string.Join(", ", summaryParts)})");
    }

    public static string ReconcileCanvasSnapshot(
        string currentContent,
        IReadOnlyList<DigitalBrain.UI.CanvasElement> canvasElements,
        IReadOnlyList<DigitalBrain.UI.CanvasEdge> canvasEdges)
    {
        ArgumentNullException.ThrowIfNull(canvasElements);
        ArgumentNullException.ThrowIfNull(canvasEdges);

        var baseContent = string.IsNullOrWhiteSpace(currentContent) ? MarkdrawApp.DefaultArchitectureScene : currentContent;
        var (header, bodyLines, footer) = SplitMarkdrawBlock(baseContent);

        var elementsById = canvasElements.ToDictionary(static e => e.Id, StringComparer.OrdinalIgnoreCase);
        var seenElementIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenEdgeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenEdgePairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var updatedLines = new List<string>(bodyLines.Count + canvasElements.Count + canvasEdges.Count);
        for (var i = 0; i < bodyLines.Count; i++)
        {
            var line = bodyLines[i];
            if (TryParseDslLine(line, i + 1) is { } parsed)
            {
                if (parsed.Kind is "arrow" or "line")
                {
                    seenEdgeIds.Add(parsed.Id);
                    if (!string.IsNullOrWhiteSpace(parsed.FromId) && !string.IsNullOrWhiteSpace(parsed.ToId))
                    {
                        seenEdgePairs.Add($"{parsed.FromId}->{parsed.ToId}");
                    }
                    updatedLines.Add(line);
                    continue;
                }

                if (elementsById.TryGetValue(parsed.Id, out var liveEl))
                {
                    seenElementIds.Add(parsed.Id);
                    updatedLines.Add(RewriteShapeLineGeometry(line, parsed, liveEl));
                    continue;
                }
            }

            updatedLines.Add(line);
        }

        foreach (var liveEl in canvasElements)
        {
            if (!seenElementIds.Add(liveEl.Id))
            {
                continue;
            }

            var kind = liveEl.Shape.ToString().ToLowerInvariant();
            if (kind == "rectangle") { kind = "rect"; }
            var safeLabel = (string.IsNullOrWhiteSpace(liveEl.Label) ? liveEl.Id : liveEl.Label).Replace("\"", "'", StringComparison.Ordinal);
            var x = (int)Math.Round(liveEl.X);
            var y = (int)Math.Round(liveEl.Y);
            var w = Math.Max(40, (int)Math.Round(liveEl.Width));
            var h = Math.Max(32, (int)Math.Round(liveEl.Height));
            var color = string.IsNullOrWhiteSpace(liveEl.Color) ? "#10b981" : liveEl.Color;
            updatedLines.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{kind} \"{safeLabel}\" id={liveEl.Id} at {x},{y} size {w}x{h} color={color}"));
        }

        foreach (var edge in canvasEdges)
        {
            var pairKey = $"{edge.FromNodeId}->{edge.ToNodeId}";
            if (seenEdgeIds.Contains(edge.Id) || seenEdgePairs.Contains(pairKey))
            {
                continue;
            }

            seenEdgeIds.Add(edge.Id);
            seenEdgePairs.Add(pairKey);
            var labelSuffix = string.IsNullOrWhiteSpace(edge.Label)
                ? string.Empty
                : $" \"{edge.Label.Replace("\"", "'", StringComparison.Ordinal)}\"";
            updatedLines.Add($"arrow {edge.FromNodeId} -> {edge.ToNodeId}{labelSuffix} id={edge.Id}");
        }

        var builder = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(header)) { builder.AppendLine(header.TrimEnd()).AppendLine(); }
        builder.AppendLine("```markdraw");
        foreach (var line in updatedLines) { builder.AppendLine(line); }
        builder.AppendLine("```");
        if (!string.IsNullOrWhiteSpace(footer)) { builder.AppendLine().AppendLine(footer.Trim()); }
        return builder.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd();
    }

    private static string RewriteShapeLineGeometry(
        string originalLine,
        MarkdrawElementSummary parsed,
        DigitalBrain.UI.CanvasElement liveEl)
    {
        var x = (int)Math.Round(liveEl.X);
        var y = (int)Math.Round(liveEl.Y);
        var w = Math.Max(40, (int)Math.Round(liveEl.Width));
        var h = Math.Max(32, (int)Math.Round(liveEl.Height));
        var updated = originalLine;

        if (!string.IsNullOrWhiteSpace(liveEl.Label) && !string.Equals(liveEl.Label, parsed.Label, StringComparison.Ordinal))
        {
            var safeLabel = liveEl.Label.Replace("\"", "'", StringComparison.Ordinal);
            updated = ShapeLineRegex().Replace(updated, $"{parsed.Kind} \"{safeLabel}\"", 1);
        }

        var atToken = string.Create(CultureInfo.InvariantCulture, $"at {x},{y}");
        updated = AtCoordsRegex().IsMatch(updated)
            ? AtCoordsRegex().Replace(updated, atToken, 1)
            : $"{updated} {atToken}";

        var sizeToken = string.Create(CultureInfo.InvariantCulture, $"size {w}x{h}");
        updated = SizeDimsRegex().IsMatch(updated)
            ? SizeDimsRegex().Replace(updated, sizeToken, 1)
            : $"{updated} {sizeToken}";

        return updated;
    }

    public static string BuildDataLineageMarkdraw(string title, IReadOnlyList<string> columns, string rowsSummary, string sourceUri)
    {
        var safeTitle = string.IsNullOrWhiteSpace(title) ? "Dataset Analysis Flow" : title.Trim();
        var colList = columns.Count > 0 ? string.Join(", ", columns.Take(5)) : "Opportunity, Account, Stage, Amount";

        return $$"""
            # {{safeTitle}} — Data Lineage & Visual Schema

            Generated by **Ino + Markdraw Studio** from `{{sourceUri}}` ({{rowsSummary}}).

            ```markdraw
            @background #0f172a
            @grid 20

            frame "{{safeTitle}} · Data Flow" id=data-frame at 40,40 size 880x400
            rect "Source: {{sourceUri}}" id=source-node at 80,110 size 250x80 fill=#1e3a8a color=#60a5fa rounded=10
            rect "Schema ({{colList}})" id=schema-node at 390,110 size 240x80 fill=#064e3b color=#34d399 rounded=10
            diamond "Aggregation & Filter" id=agg-node at 690,105 size 200x90 fill=#422006 color=#f59e0b
            rect "{{rowsSummary}}" id=summary-node at 220,275 size 280x80 fill=#1e1b4b color=#818cf8 rounded=10
            rect "Interactive Chart & CSV Export" id=chart-output at 560,275 size 260x80 fill=#3b0764 color=#c084fc rounded=10

            arrow source-node -> schema-node "Load Columns" color=#60a5fa
            arrow schema-node -> agg-node "Query & Group" color=#34d399
            arrow agg-node -> summary-node "Metrics" color=#818cf8
            arrow agg-node -> chart-output "Render UI" color=#c084fc
            ```
            """;
    }

    public static MarkdrawElementSummary[] ParseSceneElements(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) { return []; }
        var trimmed = content.Trim();
        if (trimmed.StartsWith('{') && trimmed.Contains("\"elements\"", StringComparison.Ordinal))
        {
            return ParseExcalidrawJsonElements(trimmed);
        }

        var (_, bodyLines, _) = SplitMarkdrawBlock(trimmed);
        var elements = new List<MarkdrawElementSummary>();
        for (var i = 0; i < bodyLines.Count; i++)
        {
            if (TryParseDslLine(bodyLines[i], i + 1) is { } element) { elements.Add(element); }
        }
        return [.. elements];
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static string RenderExcalidrawJson(IReadOnlyList<MarkdrawElementSummary> elements)
    {
        var excalidrawElements = elements.Select(e => (JsonNode?)new JsonObject
        {
            ["id"] = e.Id,
            ["type"] = e.Kind switch { "rect" => "rectangle", "FromId" => "arrow", _ => e.Kind },
            ["x"] = e.X,
            ["y"] = e.Y,
            ["width"] = e.Width,
            ["height"] = e.Height,
            ["strokeColor"] = e.Color ?? "#10b981",
            ["backgroundColor"] = "#1e293b",
            ["text"] = e.Label,
            ["fromId"] = e.FromId,
            ["toId"] = e.ToId,
        }).ToArray();

        return new JsonObject
        {
            ["type"] = "excalidraw",
            ["version"] = 2,
            ["source"] = "neuron://local/apps/markdraw",
            ["elements"] = new JsonArray([.. excalidrawElements]),
            ["appState"] = new JsonObject { ["viewBackgroundColor"] = "#0f172a", ["gridSize"] = 20 },
        }.ToJsonString(Indented);
    }

    public static string RenderSvgPreview(IReadOnlyList<MarkdrawElementSummary> elements)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 960 540\" width=\"960\" height=\"540\">");
        sb.AppendLine("  <rect width=\"960\" height=\"540\" fill=\"#0f172a\" rx=\"12\" />");
        var byId = elements.Where(e => e.Kind is not ("arrow" or "line")).ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var el in elements)
        {
            var stroke = string.IsNullOrWhiteSpace(el.Color) ? "#10b981" : el.Color;
            if (el.Kind is "arrow" or "line")
            {
                if (!string.IsNullOrWhiteSpace(el.FromId) && !string.IsNullOrWhiteSpace(el.ToId)
                    && byId.TryGetValue(el.FromId, out var fromEl) && byId.TryGetValue(el.ToId, out var toEl))
                {
                    var (x1, y1) = (fromEl.X + fromEl.Width / 2, fromEl.Y + fromEl.Height / 2);
                    var (x2, y2) = (toEl.X + toEl.Width / 2, toEl.Y + toEl.Height / 2);
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  <line x1=\"{x1}\" y1=\"{y1}\" x2=\"{x2}\" y2=\"{y2}\" stroke=\"{stroke}\" stroke-width=\"2.5\" />");
                }
                continue;
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"  <rect x=\"{el.X}\" y=\"{el.Y}\" width=\"{el.Width}\" height=\"{el.Height}\" rx=\"8\" fill=\"#1e293b\" stroke=\"{stroke}\" stroke-width=\"2\" />");
            var safeLabel = System.Security.SecurityElement.Escape(el.Label) ?? el.Id;
            sb.AppendLine(CultureInfo.InvariantCulture, $"  <text x=\"{el.X + 12}\" y=\"{el.Y + el.Height / 2 + 5}\" fill=\"#f8fafc\" font-family=\"Inter, sans-serif\" font-size=\"13\">{safeLabel}</text>");
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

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

    private static (string Header, List<string> BodyLines, string Footer) SplitMarkdrawBlock(string content)
    {
        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var fenceStart = normalized.IndexOf("```markdraw", StringComparison.OrdinalIgnoreCase);
        if (fenceStart >= 0)
        {
            var header = normalized[..fenceStart].TrimEnd();
            var afterStart = normalized.IndexOf('\n', fenceStart);
            if (afterStart < 0) { return (header, [], string.Empty); }

            var fenceEnd = normalized.IndexOf("```", afterStart + 1, StringComparison.Ordinal);
            var blockBody = fenceEnd >= 0 ? normalized[(afterStart + 1)..fenceEnd] : normalized[(afterStart + 1)..];
            var footer = fenceEnd >= 0 && fenceEnd + 3 < normalized.Length ? normalized[(fenceEnd + 3)..].Trim() : string.Empty;
            var lines = blockBody.Split('\n').Select(l => l.TrimEnd()).Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
            return (header, lines, footer);
        }

        var rawLines = normalized.Split('\n').Select(l => l.TrimEnd()).Where(l => !string.IsNullOrWhiteSpace(l) && !l.StartsWith('#')).ToList();
        return ("# Markdraw Canvas", rawLines, string.Empty);
    }

    private static MarkdrawElementSummary? TryParseDslLine(string rawLine, int fallbackIndex)
    {
        var line = rawLine.Trim();
        if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || line.StartsWith('@') || line.StartsWith("//", StringComparison.Ordinal))
        {
            return null;
        }

        var firstSpace = line.IndexOf(' ');
        var keyword = (firstSpace > 0 ? line[..firstSpace] : line).Trim().ToLowerInvariant();
        if (keyword is "arrow" or "line")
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

            if (string.IsNullOrWhiteSpace(fromId) || string.IsNullOrWhiteSpace(toId))
            {
                return null;
            }

            var color = MatchTokenValue(line, "color") ?? "#10b981";
            var explicitId = MatchTokenValue(line, "id") ?? $"{keyword}-{SlugId(fromId)}-{SlugId(toId)}";
            return new MarkdrawElementSummary(explicitId, keyword, label, 0, 0, 0, 0, fromId, toId, color);
        }

        if (keyword is "freedraw")
        {
            var freeId = MatchTokenValue(line, "id") ?? $"freedraw-{fallbackIndex}";
            var freeColor = MatchTokenValue(line, "color") ?? "#f59e0b";
            return new MarkdrawElementSummary(freeId, "freedraw", "User Freehand Stroke", 0, 0, 120, 60, Color: freeColor);
        }

        if (keyword is not ("rect" or "rectangle" or "ellipse" or "circle" or "diamond" or "frame" or "text" or "note"))
        {
            return null;
        }

        var kind = keyword switch
        {
            "rectangle" => "rect",
            "circle" => "ellipse",
            _ => keyword,
        };
        var id = MatchTokenValue(line, "id");
        var shapeLabel = ExtractStandaloneQuotedLabel(line) ?? id ?? $"{kind}-{fallbackIndex}";
        id ??= $"{kind}-{SlugId(shapeLabel)}";
        var (x, y) = ParsePair(MatchTokenValue(line, "at"), ',', 80 + fallbackIndex % 3 * 260, 110 + fallbackIndex / 3 * 140);
        var sizeRaw = MatchTokenValue(line, "size") ?? MatchBareDimensions(line);
        var (w, h) = ParsePair(sizeRaw, 'x', kind == "frame" ? 840 : 210, kind == "frame" ? 400 : 80);
        var strokeColor = MatchTokenValue(line, "color") ?? MatchTokenValue(line, "fill") ?? "#10b981";

        return new MarkdrawElementSummary(id, kind, shapeLabel, x, y, w, h, Color: strokeColor);
    }

    private static MarkdrawElementSummary[] ParseExcalidrawJsonElements(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("elements", out var arr) || arr.ValueKind != JsonValueKind.Array) { return []; }

            var results = new List<MarkdrawElementSummary>();
            var i = 0;
            foreach (var item in arr.EnumerateArray())
            {
                i++;
                var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? $"el-{i}" : $"el-{i}";
                var type = item.TryGetProperty("type", out var tProp) ? tProp.GetString() ?? "rect" : "rect";
                var label = item.TryGetProperty("text", out var txtProp) ? txtProp.GetString() ?? id : id;
                var x = item.TryGetProperty("x", out var xProp) && xProp.TryGetDouble(out var xd) ? (int)xd : 100;
                var y = item.TryGetProperty("y", out var yProp) && yProp.TryGetDouble(out var yd) ? (int)yd : 100;
                var w = item.TryGetProperty("width", out var wProp) && wProp.TryGetDouble(out var wd) ? (int)wd : 180;
                var h = item.TryGetProperty("height", out var hProp) && hProp.TryGetDouble(out var hd) ? (int)hd : 80;
                var fromId = item.TryGetProperty("fromId", out var fProp) ? fProp.GetString() : null;
                var toId = item.TryGetProperty("toId", out var toProp) ? toProp.GetString() : null;
                var color = item.TryGetProperty("strokeColor", out var cProp) ? cProp.GetString() : "#10b981";
                results.Add(new MarkdrawElementSummary(id, type == "rectangle" ? "rect" : type, label, x, y, w, h, fromId, toId, color));
            }
            return [.. results];
        }
        catch (JsonException) { return []; }
    }

    private static List<string> SynthesizeDslFromPrompt(string prompt, IReadOnlyList<MarkdrawElementSummary> existing)
    {
        var trimmed = prompt.Trim();
        var results = trimmed.Split('\n').Where(l => TryParseDslLine(l, existing.Count + 1) is not null).Select(l => l.Trim()).ToList();
        if (results.Count > 0) { return results; }

        var quoted = QuotedLabelRegex().Matches(trimmed)
            .Select(m => m.Groups[1].Value.Trim())
            .Where(s => s.Length > 1)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (quoted.Count == 0)
        {
            var cleaned = Regex.Replace(
                trimmed,
                @"^(?:please\s+)?(?:in\s+markdraw\s+|on\s+the\s+canvas\s+)?(?:add|draw|sketch|create|diagram|connect|patch|put)\s+(?:a\s+|an\s+|the\s+)?",
                string.Empty,
                RegexOptions.IgnoreCase).Trim();

            quoted.AddRange(Regex.Split(cleaned, @"\s+(?:and|connected\s+to|->|to|with)\s+", RegexOptions.IgnoreCase)
                .Select(p => Regex.Replace(p, @"\b(?:node|box|shape|rect|rectangle|ellipse|diamond|on\s+canvas|in\s+markdraw)\b", string.Empty, RegexOptions.IgnoreCase).Trim(' ', '.', ',', '"', '\''))
                .Where(p => p.Length >= 2)
                .Take(4));
        }

        if (quoted.Count == 0) { quoted.Add("Ino Co-Drawn Node"); }

        var shapes = existing.Where(e => e.Kind is not ("arrow" or "line" or "frame")).ToList();
        var baseIndex = shapes.Count;
        var previousId = shapes.LastOrDefault()?.Id;
        var shapeKind = trimmed.Contains("diamond", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("decision", StringComparison.OrdinalIgnoreCase)
            ? "diamond"
            : trimmed.Contains("ellipse", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("circle", StringComparison.OrdinalIgnoreCase)
                ? "ellipse"
                : "rect";

        foreach (var label in quoted)
        {
            var id = SlugId(label);
            if (existing.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase) || e.Label.Contains(label, StringComparison.OrdinalIgnoreCase)) is { } existingMatch)
            {
                previousId = existingMatch.Id;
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

        return results;
    }

    private static IEnumerable<string> ExtractRemovalsFromPrompt(string prompt)
    {
        var match = RemoveNodeRegex().Match(prompt);
        if (!match.Success) { yield break; }
        var target = match.Groups["id"].Value.Trim(' ', '"', '\'', '.', ',');
        if (!string.IsNullOrWhiteSpace(target))
        {
            yield return SlugId(target);
            yield return target;
        }
    }

    private static string? MatchTokenValue(string line, string key)
    {
        var pattern = key is "at" or "size"
            ? $@"\b{Regex.Escape(key)}(?:=|\s+)(?<val>[^\s]+)"
            : $@"\b{Regex.Escape(key)}=(?<val>[^\s]+)";
        var m = Regex.Match(line, pattern, RegexOptions.IgnoreCase);
        return m.Success ? m.Groups["val"].Value.Trim('"', '\'') : null;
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
    {
        var match = BareDimensionsRegex().Match(line);
        return match.Success ? match.Groups["dims"].Value : null;
    }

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

    [GeneratedRegex(@"^(?<kind>rect|ellipse|diamond|frame|text|note)\s+""(?<label>[^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ShapeLineRegex();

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

    [GeneratedRegex(@"\b(?:remove|delete|drop)\s+(?:node|box|shape|element)?\s*(?<id>[a-zA-Z0-9_\-]+)", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex RemoveNodeRegex();

    [GeneratedRegex(@"\bat\s+-?\d+\s*,\s*-?\d+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex AtCoordsRegex();

    [GeneratedRegex(@"\bsize\s+\d+\s*x\s*\d+", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex SizeDimsRegex();
}
