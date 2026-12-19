using System.Text.Json;

namespace IntoChat.OS.Modules.Cli;

internal static class GeminiCliOutputParser
{
    public static GeminiPromptResult ParsePromptResult(CliCommandResult raw, string? requestedModel)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var trimmed = raw.StandardOutput.Trim();
        if (TryExtractJsonObject(trimmed, out var json))
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var response = ReadString(root, "response")
                ?? ReadString(root, "text")
                ?? ReadString(root, "output")
                ?? trimmed;
            var sessionId = ReadString(root, "session_id") ?? ReadString(root, "sessionId");
            var model = ReadString(root, "model") ?? requestedModel;
            return new GeminiPromptResult(response, sessionId, model, raw.ExitCode, raw.StandardOutput, raw.StandardError, raw.ElapsedMs);
        }

        return new GeminiPromptResult(trimmed, SessionId: null, requestedModel, raw.ExitCode, raw.StandardOutput, raw.StandardError, raw.ElapsedMs);
    }

    private static bool TryExtractJsonObject(string text, out string json)
    {
        json = string.Empty;
        if (string.IsNullOrWhiteSpace(text)) { return false; }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }

        var candidate = text[start..(end + 1)];
        try
        {
            using var _ = JsonDocument.Parse(candidate);
            json = candidate;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReadString(JsonElement root, string propertyName)
        => root.ValueKind == JsonValueKind.Object
            && root.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.String
                ? prop.GetString()
                : null;
}
