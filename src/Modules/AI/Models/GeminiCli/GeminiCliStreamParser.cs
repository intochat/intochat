using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.GeminiCli;

internal static class GeminiCliStreamParser
{
    internal static bool TryParseLine(
        string line,
        string? fallbackModelId,
        out ChatResponseUpdate? update,
        out string? errorMessage)
    {
        update = null;
        errorMessage = null;

        var trimmed = line?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith('{') || !trimmed.EndsWith('}'))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            return ParseEvent(doc.RootElement, fallbackModelId, out update, out errorMessage);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ParseEvent(
        JsonElement root,
        string? fallbackModelId,
        out ChatResponseUpdate? update,
        out string? errorMessage)
    {
        update = null;
        errorMessage = null;
        if (root.ValueKind != JsonValueKind.Object) { return false; }

        var type = GeminiCliJsonParser.ReadStringProperty(root, "type");
        if (TryExtractStreamError(root, type, out errorMessage)) { return false; }

        var modelId = GeminiCliJsonParser.ReadStringProperty(root, "model") ?? fallbackModelId;
        var responseId = GeminiCliJsonParser.ReadStringProperty(root, "session_id") ?? GeminiCliJsonParser.ReadStringProperty(root, "id");
        update = type?.ToLowerInvariant() switch
        {
            "message" => ParseMessageEvent(root, modelId, responseId),
            "content" or "delta" => ParseDeltaEvent(root, modelId, responseId),
            "result" => ParseResultEvent(root, modelId, responseId),
            _ => null,
        };
        return update is not null;
    }

    private static bool TryExtractStreamError(JsonElement root, string? type, out string? errorMessage)
    {
        if (string.Equals(type, "error", StringComparison.OrdinalIgnoreCase))
        {
            errorMessage = GeminiCliJsonParser.ReadStringProperty(root, "message")
                ?? GeminiCliJsonParser.ReadStringProperty(root, "error")
                ?? "Unknown Gemini CLI streaming error.";
            return true;
        }

        return GeminiCliJsonParser.TryReadErrorMessage(root, out errorMessage);
    }

    private static ChatResponseUpdate? ParseMessageEvent(JsonElement root, string? modelId, string? responseId)
    {
        var role = GeminiCliJsonParser.ReadStringProperty(root, "role");
        if (role is not null
            && !string.Equals(role, "assistant", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(role, "model", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var content = GeminiCliJsonParser.ReadStringProperty(root, "content") ?? GeminiCliJsonParser.ReadStringProperty(root, "text");
        return string.IsNullOrEmpty(content)
            ? null
            : new ChatResponseUpdate(ChatRole.Assistant, content) { ModelId = modelId, ResponseId = responseId };
    }

    private static ChatResponseUpdate? ParseDeltaEvent(JsonElement root, string? modelId, string? responseId)
    {
        var delta = GeminiCliJsonParser.ReadStringProperty(root, "delta")
            ?? GeminiCliJsonParser.ReadStringProperty(root, "text")
            ?? GeminiCliJsonParser.ReadStringProperty(root, "content");
        return string.IsNullOrEmpty(delta)
            ? null
            : new ChatResponseUpdate(ChatRole.Assistant, delta) { ModelId = modelId, ResponseId = responseId };
    }

    private static ChatResponseUpdate ParseResultEvent(JsonElement root, string? modelId, string? responseId)
    {
        var contents = new List<AIContent>();
        var responseText = GeminiCliJsonParser.ReadStringProperty(root, "response");
        if (!string.IsNullOrEmpty(responseText))
        {
            contents.Add(new TextContent(responseText));
        }

        if (GeminiCliJsonParser.ExtractUsage(root) is { } usage)
        {
            contents.Add(new UsageContent(usage));
        }

        return new ChatResponseUpdate(ChatRole.Assistant, contents)
        {
            ModelId = modelId,
            ResponseId = responseId,
            FinishReason = ChatFinishReason.Stop,
        };
    }
}
