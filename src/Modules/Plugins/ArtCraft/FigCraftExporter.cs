using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Xml;
using DigitalBrain;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Tools;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed record FigCraftTokensExport(
    [property: JsonPropertyName("$schema")] string Schema,
    [property: JsonPropertyName("name")] JsonNode? Name,
    [property: JsonPropertyName("styles")] JsonNode? Styles,
    [property: JsonPropertyName("variables")] JsonNode? Variables);

internal sealed record FigCraftExportSummary(
    [property: JsonPropertyName("exported")] bool Exported,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("bytes")] long Bytes);

internal static class FigCraftExporter
{
    public static ToolResult Screenshot(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var physical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "path"));
        var format = (FigCraftArchiveIo.GetString(args, "format") ?? "png").Trim().ToLowerInvariant();
        var pageId = FigCraftArchiveIo.GetInt(args, "pageId");
        if (format == "png" && pageId is null && FigCraftArchiveIo.TryReadThumbnailBytes(physical) is { Length: > 0 } png)
        {
            return new ToolResult(false, $"{{\"format\":\"png\",\"bytes\":{png.Length},\"source\":\"embedded-thumbnail\"}}", [new ToolBlob("image/png", Convert.ToBase64String(png))]);
        }
        var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(physical);
        var svgBytes = Encoding.UTF8.GetBytes(RenderPageSvgPreview(docObj, pageId));
        return new ToolResult(false, $"{{\"format\":\"svg\",\"bytes\":{svgBytes.Length}}}", [new ToolBlob("image/svg+xml", Convert.ToBase64String(svgBytes))]);
    }

    public static ToolResult Export(
        ConcurrentDictionary<string, ActiveFigCraftDocument> openByBrain,
        BrainId brain,
        string workspaceMountRoot,
        JsonElement args)
    {
        var outRaw = FigCraftArchiveIo.GetString(args, "path") ?? throw new ArgumentException("Export requires 'path'.");
        var format = (FigCraftArchiveIo.GetString(args, "format") ?? Path.GetExtension(outRaw).TrimStart('.')).Trim().ToLowerInvariant();
        var sourcePhysical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, FigCraftArchiveIo.GetString(args, "sourcePath"));
        var targetPhysical = FigCraftPathResolver.ResolvePhysicalPath(openByBrain, brain, workspaceMountRoot, outRaw, allowNonExistent: true);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPhysical)!);
        WriteExportTarget(sourcePhysical, targetPhysical, format, FigCraftArchiveIo.GetInt(args, "pageId"));
        var summary = new FigCraftExportSummary(true, targetPhysical, format, new FileInfo(targetPhysical).Length);
        return new ToolResult(false, JsonSerializer.Serialize(summary, PluginsPascalJsonContext.Default.FigCraftExportSummary), []);
    }

    private static void WriteExportTarget(string sourcePhysical, string targetPhysical, string format, int? pageId)
    {
        if (format is "svg")
        {
            var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(sourcePhysical);
            File.WriteAllText(targetPhysical, RenderPageSvgPreview(docObj, pageId), Encoding.UTF8);
        }
        else if (format is "tokens" or "json" or "w3c-dtcg")
        {
            var (docObj, _) = FigCraftArchiveIo.LoadDocumentJson(sourcePhysical);
            var export = new FigCraftTokensExport(
                "https://design-tokens.github.io/community-group/format/",
                docObj["name"]?.DeepClone(),
                docObj["styles"]?.DeepClone(),
                docObj["variables"]?.DeepClone());
            File.WriteAllText(targetPhysical, JsonSerializer.Serialize(export, PluginsPascalJsonContext.Default.FigCraftTokensExport), Encoding.UTF8);
        }
        else if (!string.Equals(Path.GetFullPath(sourcePhysical), Path.GetFullPath(targetPhysical), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourcePhysical, targetPhysical, overwrite: true);
        }
    }

    private static string RenderPageSvgPreview(JsonObject docObj, int? requestedPageId)
    {
        var nodes = docObj["nodes"] as JsonObject;
        var pages = docObj["pages"] as JsonArray;
        var pageId = requestedPageId ?? (pages is { Count: > 0 } ? pages[0]?.GetValue<int>() : null) ?? 1;
        var pageNode = nodes?[pageId.ToString(CultureInfo.InvariantCulture)] as JsonObject;
        var pageTitle = pageNode?["name"]?.GetValue<string>() ?? "FigCraft Preview";
        using var sw = new StringWriter(CultureInfo.InvariantCulture);
        using (var xml = XmlWriter.Create(sw, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            WriteSvgBody(xml, pageTitle, pageNode, nodes);
        }
        return sw.ToString();
    }

    private static void WriteSvgBody(XmlWriter xml, string pageTitle, JsonObject? pageNode, JsonObject? nodes)
    {
        xml.WriteStartElement("svg", "http://www.w3.org/2000/svg");
        xml.WriteAttributeString("viewBox", "0 0 960 540");
        xml.WriteAttributeString("width", "960");
        xml.WriteAttributeString("height", "540");
        WriteRect(xml, 0, 0, 960, 540, "#0b0e14", null, null);
        WriteText(xml, 28, 38, "#e6ecf5", "18", pageTitle);
        WriteFrameBoxes(xml, pageNode, nodes);
        xml.WriteEndElement();
    }

    private static void WriteFrameBoxes(XmlWriter xml, JsonObject? pageNode, JsonObject? nodes)
    {
        if (pageNode?["children"] is not JsonArray children || nodes is null) { return; }
        var x = 28;
        var y = 64;
        foreach (var ch in children)
        {
            if (nodes[ch?.ToString() ?? ""] is not JsonObject fn) { continue; }
            var fw = Math.Clamp((int)(fn["width"]?.GetValue<double>() ?? 260), 180, 280);
            var fh = Math.Clamp((int)(fn["height"]?.GetValue<double>() ?? 160), 100, 180);
            WriteRect(xml, x, y, fw, fh, "#161c2a", "#2c3a52", "10");
            WriteText(xml, x + 14, y + 26, "#8ab4f8", "13", fn["name"]?.GetValue<string>() ?? "Frame");
            x += fw + 20;
            if (x > 700) { x = 28; y += 200; }
        }
    }

    private static void WriteRect(XmlWriter xml, int x, int y, int w, int h, string fill, string? stroke, string? rx)
    {
        xml.WriteStartElement("rect");
        if (x != 0) { xml.WriteAttributeString("x", x.ToString(CultureInfo.InvariantCulture)); }
        if (y != 0) { xml.WriteAttributeString("y", y.ToString(CultureInfo.InvariantCulture)); }
        xml.WriteAttributeString("width", w.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("height", h.ToString(CultureInfo.InvariantCulture));
        if (rx is not null) { xml.WriteAttributeString("rx", rx); }
        xml.WriteAttributeString("fill", fill);
        if (stroke is not null) { xml.WriteAttributeString("stroke", stroke); }
        xml.WriteEndElement();
    }

    private static void WriteText(XmlWriter xml, int x, int y, string fill, string fontSize, string value)
    {
        xml.WriteStartElement("text");
        xml.WriteAttributeString("x", x.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("y", y.ToString(CultureInfo.InvariantCulture));
        xml.WriteAttributeString("fill", fill);
        xml.WriteAttributeString("font-family", "Inter,sans-serif");
        xml.WriteAttributeString("font-size", fontSize);
        xml.WriteAttributeString("font-weight", "600");
        xml.WriteString(value);
        xml.WriteEndElement();
    }
}
