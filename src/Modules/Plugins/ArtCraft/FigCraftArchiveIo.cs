using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace IntoChat.OS.Modules.ArtCraft;

internal sealed record ActiveFigCraftDocument(string PhysicalPath, string StoredPath, string? CompanionDirectory);

internal static class FigCraftArchiveIo
{
    public static (JsonObject Document, bool HasThumbnail) LoadDocumentJson(string zipPath)
    {
        using var fs = File.OpenRead(zipPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var docEntry = zip.GetEntry("document.json")
            ?? throw new InvalidDataException($"'{Path.GetFileName(zipPath)}' is not a valid .figcraft archive (missing document.json).");
        var hasThumb = zip.GetEntry("thumbnail.png") is not null;
        using var entryStream = docEntry.Open();
        var parsed = JsonNode.Parse(entryStream) as JsonObject
            ?? throw new InvalidDataException($"'{Path.GetFileName(zipPath)}' document.json root must be a JSON object.");
        return (parsed, hasThumb);
    }

    public static byte[]? TryReadThumbnailBytes(string zipPath)
    {
        if (!File.Exists(zipPath)) { return null; }
        using var fs = File.OpenRead(zipPath);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var thumb = zip.GetEntry("thumbnail.png");
        if (thumb is null) { return null; }
        using var ms = new MemoryStream();
        using var s = thumb.Open();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static void SaveFigCraftArchive(string outputPath, JsonObject docObj, byte[]? thumbnailPng)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        var tmp = $"{outputPath}.{Guid.NewGuid():N}.tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var docEntry = zip.CreateEntry("document.json", CompressionLevel.Optimal);
            using (var writer = new StreamWriter(docEntry.Open(), new UTF8Encoding(false)))
            {
                writer.Write(SerializeNode(docObj, indented: true));
            }
            if (thumbnailPng is { Length: > 0 })
            {
                var thumbEntry = zip.CreateEntry("thumbnail.png", CompressionLevel.Optimal);
                using var ts = thumbEntry.Open();
                ts.Write(thumbnailPng, 0, thumbnailPng.Length);
            }
        }
        File.Move(tmp, outputPath, overwrite: true);
    }

    public static JsonArray ExtractPageSummaries(JsonObject docObj)
    {
        var arr = new JsonArray();
        if (docObj["pages"] is not JsonArray pages || docObj["nodes"] is not JsonObject nodes) { return arr; }
        foreach (var p in pages)
        {
            var pid = p?.ToString() ?? "";
            if (nodes[pid] is not JsonObject pn) { continue; }
            arr.Add((JsonNode)new JsonObject
            {
                ["id"] = pn["id"]?.DeepClone(),
                ["name"] = pn["name"]?.GetValue<string>() ?? $"Page {pid}",
                ["topLevelFrameCount"] = (pn["children"] as JsonArray)?.Count ?? 0,
            });
        }
        return arr;
    }

    public static string? GetString(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    public static int? GetInt(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetInt32(out var i)
            ? i
            : null;

    public static double? GetDouble(JsonElement el, string prop)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out var v) && v.TryGetDouble(out var d)
            ? d
            : null;

    public static string SerializeNode(JsonNode node, bool indented = false)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions
        {
            Indented = indented,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            node.WriteTo(writer);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
