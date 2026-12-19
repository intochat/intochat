using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.Anthropic;

internal static class AnthropicRequestBuilder
{
    private const string AnthropicVersion = "2023-06-01";
    private const int DefaultMaxTokens = 4096;
    private static readonly JsonElement EmptyObjectSchema = ParseStaticJson("""{"type":"object","properties":{}}""");

    internal static HttpRequestMessage CreateHttpRequest(Uri messagesUri, string apiKey, AnthropicMessagesRequest payload)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, AnthropicWireJsonContext.Default.AnthropicMessagesRequest);
        var req = new HttpRequestMessage(HttpMethod.Post, messagesUri)
        {
            Content = new ByteArrayContent(jsonBytes),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
        return req;
    }

    internal static AnthropicMessagesRequest Build(
        string defaultModel,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        bool stream)
    {
        var systemParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            systemParts.Add(options.Instructions!);
        }

        var wireMessages = BuildWireMessages(messages, systemParts);
        var wireTools = BuildWireTools(options?.Tools);

        return new AnthropicMessagesRequest(
            Model: string.IsNullOrWhiteSpace(options?.ModelId) ? defaultModel : options!.ModelId!,
            MaxTokens: options?.MaxOutputTokens is > 0 ? options.MaxOutputTokens.Value : DefaultMaxTokens,
            Messages: [.. wireMessages],
            System: systemParts.Count > 0 ? string.Join("\n\n", systemParts) : null,
            Temperature: options?.Temperature,
            TopP: options?.TopP,
            TopK: options?.TopK,
            StopSequences: options?.StopSequences is { Count: > 0 } stops ? [.. stops] : null,
            Tools: wireTools is { Count: > 0 } ? [.. wireTools] : null,
            Stream: stream ? true : null);
    }

    internal static ChatFinishReason? MapFinishReason(string? stopReason) => stopReason switch
    {
        "end_turn" or "stop_sequence" => ChatFinishReason.Stop,
        "max_tokens" => ChatFinishReason.Length,
        "tool_use" => ChatFinishReason.ToolCalls,
        _ => null,
    };

    private static List<AnthropicMessageWire> BuildWireMessages(IEnumerable<ChatMessage> messages, List<string> systemParts)
    {
        var wireMessages = new List<AnthropicMessageWire>();
        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.System) { if (!string.IsNullOrWhiteSpace(msg.Text)) { systemParts.Add(msg.Text); } continue; }
            var (role, blocks) = ConvertMessage(msg);
            if (blocks.Count == 0) { continue; }
            if (wireMessages.Count > 0 && string.Equals(wireMessages[^1].Role, role, StringComparison.Ordinal))
            {
                var prev = wireMessages[^1];
                wireMessages[^1] = prev with { Content = [.. prev.Content, .. blocks] };
            }
            else { wireMessages.Add(new AnthropicMessageWire(role, [.. blocks])); }
        }

        if (wireMessages.Count == 0) { wireMessages.Add(new AnthropicMessageWire("user", [new AnthropicContentBlockWire("text", Text: " ")])); }
        return wireMessages;
    }

    private static (string Role, List<AnthropicContentBlockWire> Blocks) ConvertMessage(ChatMessage msg)
    {
        var blocks = new List<AnthropicContentBlockWire>();
        var role = msg.Role == ChatRole.Assistant ? "assistant" : "user";
        foreach (var content in msg.Contents)
        {
            if (TryConvertContent(content, out var block, out var forcesUserRole))
            {
                if (forcesUserRole) { role = "user"; }
                blocks.Add(block);
            }
        }

        if (blocks.Count == 0 && !string.IsNullOrEmpty(msg.Text))
        {
            blocks.Add(new AnthropicContentBlockWire("text", Text: msg.Text));
        }

        return (role, blocks);
    }

    private static bool TryConvertContent(AIContent content, out AnthropicContentBlockWire block, out bool forcesUserRole)
    {
        forcesUserRole = false;
        switch (content)
        {
            case TextContent tc when !string.IsNullOrEmpty(tc.Text):
                block = new AnthropicContentBlockWire("text", Text: tc.Text); return true;
            case DataContent dc when dc.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase):
                block = new AnthropicContentBlockWire("image", Source: new AnthropicImageSourceWire("base64", dc.MediaType, Convert.ToBase64String(dc.Data.Span))); return true;
            case FunctionCallContent fc:
                using (var doc = JsonDocument.Parse(AiToolArgumentsJson.SerializeObjectMap(fc.Arguments)))
                { block = new AnthropicContentBlockWire("tool_use", Id: fc.CallId, Name: fc.Name, Input: doc.RootElement.Clone()); }
                return true;
            case FunctionResultContent fr:
                forcesUserRole = true;
                block = new AnthropicContentBlockWire("tool_result", ToolUseId: fr.CallId, ToolResultContent: FormatResultText(fr.Result), IsError: fr.Exception is not null ? true : null);
                return true;
            default: block = null!; return false;
        }
    }

    private static string FormatResultText(object? result) => result switch
    {
        null => string.Empty,
        string s => s,
        JsonElement je => je.GetRawText(),
        _ => result.ToString() ?? string.Empty,
    };

    private static List<AnthropicToolWire>? BuildWireTools(IList<AITool>? tools)
    {
        if (tools is not { Count: > 0 })
        {
            return null;
        }

        var wireTools = new List<AnthropicToolWire>();
        foreach (var tool in tools)
        {
            if (tool is HostedWebSearchTool)
            {
                wireTools.Add(new AnthropicToolWire(Name: "web_search", Type: "web_search_20250305"));
            }
            else if (tool is AIFunction fn)
            {
                var schema = fn.JsonSchema.ValueKind == JsonValueKind.Object ? fn.JsonSchema.Clone() : EmptyObjectSchema;
                wireTools.Add(new AnthropicToolWire(
                    Name: fn.Name,
                    Description: string.IsNullOrWhiteSpace(fn.Description) ? null : fn.Description,
                    InputSchema: schema));
            }
        }

        return wireTools;
    }

    private static JsonElement ParseStaticJson(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
