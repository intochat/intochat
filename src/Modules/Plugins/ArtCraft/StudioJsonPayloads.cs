using System.Text;
using System.Text.Json;

namespace IntoChat.OS.Modules.ArtCraft;

internal static class StudioJsonPayloads
{
    public static string NormalizeJsonObject(string? rawJson, string paramName)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) { return "{}"; }
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("JSON payload must be a JSON object.", paramName);
            }
            return doc.RootElement.GetRawText();
        }
        catch (JsonException ex)
        {
            throw new ArgumentException($"Invalid JSON object payload: {ex.Message}", paramName, ex);
        }
    }

    public static string BuildPath(string path) => WriteObject(w => w.WriteString("path", path));

    public static string BuildPathsArray(string path) => WriteObject(w =>
    {
        w.WriteStartArray("paths");
        w.WriteStringValue(path);
        w.WriteEndArray();
    });

    public static string BuildPreviewFormat(string format) => WriteObject(w => w.WriteString("format", format));

    public static string BuildNewCanvas(int width, int height, string name) => WriteObject(w =>
    {
        w.WriteNumber("width", width);
        w.WriteNumber("height", height);
        w.WriteString("name", name);
    });

    public static string BuildDocSave(int docId, string path) => WriteObject(w =>
    {
        w.WriteNumber("doc", docId);
        w.WriteString("path", path);
    });

    public static string BuildFormatSave(string path, string format) => WriteObject(w =>
    {
        w.WriteString("path", path);
        w.WriteString("format", format);
    });

    public static string BuildStudioCommand(string commandField, string commandId, string validatedParamsObjectJson) => WriteObject(w =>
    {
        w.WriteString(commandField, commandId);
        w.WritePropertyName("params");
        using var paramsDoc = JsonDocument.Parse(validatedParamsObjectJson);
        paramsDoc.RootElement.WriteTo(w);
    });

    public static string BuildNativeCommand(string commandId, string inputPath, string outputPath, string validatedParamsObjectJson) => WriteObject(w =>
    {
        w.WriteString("command", commandId);
        w.WriteString("path", inputPath);
        w.WriteString("outputPath", outputPath);
        w.WritePropertyName("params");
        using var paramsDoc = JsonDocument.Parse(validatedParamsObjectJson);
        paramsDoc.RootElement.WriteTo(w);
    });

    public static int? TryExtractDocumentId(string? jsonText)
    {
        if (string.IsNullOrWhiteSpace(jsonText)) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(jsonText);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && (doc.RootElement.TryGetProperty("doc", out var prop) || doc.RootElement.TryGetProperty("id", out prop))
                && prop.TryGetInt32(out var id))
            {
                return id;
            }
        }
        catch (JsonException) { return null; }
        return null;
    }

    private static string WriteObject(Action<Utf8JsonWriter> writeProperties)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            writer.WriteStartObject();
            writeProperties(writer);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
