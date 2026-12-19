using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Connections;

internal static class InferenceNodeProtocolMapper
{
    internal static (string Url, string Title, string? Token) ParseBearerPayload(string rawSecretValue, string fallbackUrl, string fallbackTitle)
    {
        if (string.IsNullOrWhiteSpace(rawSecretValue)) { return (fallbackUrl, fallbackTitle, null); }
        var trimmed = rawSecretValue.Trim();
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;
                var url = root.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String ? u.GetString() ?? fallbackUrl : fallbackUrl;
                var title = root.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? fallbackTitle : fallbackTitle;
                var token = root.TryGetProperty("token", out var k) && k.ValueKind == JsonValueKind.String ? k.GetString() : null;
                return (url, title, string.IsNullOrWhiteSpace(token) ? null : token.Trim());
            }
            catch (JsonException) { return (fallbackUrl, fallbackTitle, trimmed); }
        }
        return (fallbackUrl, fallbackTitle, trimmed);
    }

    internal static List<ChatMessage> MapMessages(InferenceChatTurnMessage[] source)
    {
        var list = new List<ChatMessage>(source.Length);
        foreach (var msg in source)
        {
            var role = msg.Role.ToLowerInvariant() switch { "system" => ChatRole.System, "assistant" => ChatRole.Assistant, "tool" => ChatRole.Tool, _ => ChatRole.User };
            if (role == ChatRole.Tool && !string.IsNullOrWhiteSpace(msg.CallId))
            {
                list.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent(msg.CallId, msg.Text)]));
            }
            else if (role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(msg.CallId) && !string.IsNullOrWhiteSpace(msg.ToolName))
            {
                var contents = new List<AIContent>();
                if (!string.IsNullOrEmpty(msg.Text)) { contents.Add(new TextContent(msg.Text)); }
                contents.Add(new FunctionCallContent(msg.CallId, msg.ToolName, TryParseArgs(msg.ArgumentsJson)));
                list.Add(new ChatMessage(ChatRole.Assistant, contents));
            }
            else { list.Add(new ChatMessage(role, msg.Text)); }
        }
        return list;
    }

    internal static Dictionary<string, object?>? TryParseArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) { return null; }
        try { return AiToolArgumentsJson.DeserializeObjectMap(json); }
        catch (JsonException) { return null; }
    }

    internal static ChatOptions BuildChatOptions(string modelId, int? maxOutputTokens, float? temperature, InferenceChatToolSpec[]? tools)
    {
        var options = new ChatOptions { ModelId = modelId, MaxOutputTokens = maxOutputTokens, Temperature = temperature };
        if (tools is { Length: > 0 })
        {
            options.Tools = [.. tools.Select(BuildSchemaOnlyTool)];
        }
        return options;
    }

    internal static InferenceChatToolCall[] ToWireToolCalls(IEnumerable<FunctionCallContent> calls)
        => calls.Select(static fc => new InferenceChatToolCall(
            fc.CallId,
            fc.Name,
            fc.Arguments is null ? "{}" : AiToolArgumentsJson.SerializeObjectMap(fc.Arguments))).ToArray();

    private static AITool BuildSchemaOnlyTool(InferenceChatToolSpec spec)
    {
        JsonElement schema;
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(spec.ParametersJson) ? "{\"type\":\"object\"}" : spec.ParametersJson);
            schema = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var doc = JsonDocument.Parse("{\"type\":\"object\"}");
            schema = doc.RootElement.Clone();
        }
        return new SchemaDeclarationFunction(spec.Name, spec.Description, schema);
    }

    private sealed partial class SchemaDeclarationFunction(string name, string description, JsonElement schema) : AIFunctionDeclaration
    {
        public override string Name => name;
        public override string Description => description;
        public override JsonElement JsonSchema => schema;
    }
}
