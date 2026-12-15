using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.Anthropic;

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(AnthropicMessagesRequest))]
[JsonSerializable(typeof(AnthropicMessageWire))]
[JsonSerializable(typeof(AnthropicContentBlockWire))]
[JsonSerializable(typeof(AnthropicImageSourceWire))]
[JsonSerializable(typeof(AnthropicToolWire))]
[JsonSerializable(typeof(AnthropicMessagesResponse))]
[JsonSerializable(typeof(AnthropicStreamEventWire))]
[JsonSerializable(typeof(AnthropicUsageWire))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class AnthropicWireJsonContext : JsonSerializerContext;

internal sealed record AnthropicMessagesRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("max_tokens")] int MaxTokens,
    [property: JsonPropertyName("messages")] AnthropicMessageWire[] Messages,
    [property: JsonPropertyName("system")] string? System = null,
    [property: JsonPropertyName("temperature")] float? Temperature = null,
    [property: JsonPropertyName("top_p")] float? TopP = null,
    [property: JsonPropertyName("top_k")] int? TopK = null,
    [property: JsonPropertyName("stop_sequences")] string[]? StopSequences = null,
    [property: JsonPropertyName("tools")] AnthropicToolWire[]? Tools = null,
    [property: JsonPropertyName("stream")] bool? Stream = null);

internal sealed record AnthropicMessageWire(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] AnthropicContentBlockWire[] Content);

internal sealed record AnthropicContentBlockWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("name")] string? Name = null,
    [property: JsonPropertyName("input")] JsonElement? Input = null,
    [property: JsonPropertyName("tool_use_id")] string? ToolUseId = null,
    [property: JsonPropertyName("content")] string? ToolResultContent = null,
    [property: JsonPropertyName("is_error")] bool? IsError = null,
    [property: JsonPropertyName("source")] AnthropicImageSourceWire? Source = null);

internal sealed record AnthropicImageSourceWire(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("data")] string Data);

internal sealed record AnthropicToolWire(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type")] string? Type = null,
    [property: JsonPropertyName("description")] string? Description = null,
    [property: JsonPropertyName("input_schema")] JsonElement? InputSchema = null);

internal sealed record AnthropicMessagesResponse(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("role")] string? Role,
    [property: JsonPropertyName("model")] string? Model,
    [property: JsonPropertyName("content")] AnthropicContentBlockWire[]? Content,
    [property: JsonPropertyName("stop_reason")] string? StopReason,
    [property: JsonPropertyName("usage")] AnthropicUsageWire? Usage);

internal sealed record AnthropicUsageWire(
    [property: JsonPropertyName("input_tokens")] long? InputTokens,
    [property: JsonPropertyName("output_tokens")] long? OutputTokens);

internal sealed record AnthropicStreamEventWire(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("index")] int? Index,
    [property: JsonPropertyName("message")] AnthropicMessagesResponse? Message,
    [property: JsonPropertyName("content_block")] AnthropicContentBlockWire? ContentBlock,
    [property: JsonPropertyName("delta")] AnthropicStreamDeltaWire? Delta,
    [property: JsonPropertyName("usage")] AnthropicUsageWire? Usage);

internal sealed record AnthropicStreamDeltaWire(
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("text")] string? Text,
    [property: JsonPropertyName("partial_json")] string? PartialJson,
    [property: JsonPropertyName("stop_reason")] string? StopReason);

/// <summary>
/// AOT-clean, zero-reflection <see cref="IChatClient"/> implementation for the Anthropic Messages REST API (<c>/v1/messages</c>).
/// Supports text, base64 image inputs, function tool calling, hosted <c>web_search_20250305</c>, and SSE streaming.
/// </summary>
public sealed class AnthropicMessagesChatClient : IChatClient
{
    private const string AnthropicVersion = "2023-06-01";
    private const int DefaultMaxTokens = 4096;
    private static readonly JsonElement EmptyObjectSchema = ParseStaticJson("""{"type":"object","properties":{}}""");

    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly Uri _messagesUri;
    private readonly string _defaultModel;
    private readonly bool _disposeHttp;

    public AnthropicMessagesChatClient(HttpClient httpClient, string apiKey, string baseUrl, string defaultModel, bool disposeHttp = false)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultModel);
        _http = httpClient;
        _apiKey = apiKey;
        var trimmed = baseUrl.TrimEnd('/');
        var path = trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? trimmed + "/messages"
            : trimmed + "/v1/messages";
        _messagesUri = new Uri(path, UriKind.Absolute);
        _defaultModel = defaultModel;
        _disposeHttp = disposeHttp;
        Metadata = new ChatClientMetadata("anthropic", _messagesUri, _defaultModel);
    }

    public ChatClientMetadata Metadata { get; }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
        if (_disposeHttp)
        {
            _http.Dispose();
        }
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var payload = BuildRequest(messages, options, stream: false);
        using var req = CreateHttpRequest(payload);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var bodyBytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Anthropic Messages API returned HTTP {(int)resp.StatusCode}: {Encoding.UTF8.GetString(bodyBytes)}",
                null,
                resp.StatusCode);
        }

        var parsed = JsonSerializer.Deserialize(bodyBytes, AnthropicWireJsonContext.Default.AnthropicMessagesResponse)
            ?? throw new JsonException("Anthropic returned an empty JSON response.");

        var contents = new List<AIContent>();
        if (parsed.Content is not null)
        {
            foreach (var block in parsed.Content)
            {
                if (string.Equals(block.Type, "text", StringComparison.Ordinal) && block.Text is not null)
                {
                    contents.Add(new TextContent(block.Text));
                }
                else if (string.Equals(block.Type, "tool_use", StringComparison.Ordinal) && block.Id is not null && block.Name is not null)
                {
                    var args = block.Input is { } inputElem
                        ? AiToolArgumentsJson.DeserializeObjectMap(inputElem.GetRawText())
                        : null;
                    contents.Add(new FunctionCallContent(block.Id, block.Name, args));
                }
            }
        }

        var assistantMessage = new ChatMessage(ChatRole.Assistant, contents);
        var chatResponse = new ChatResponse(assistantMessage)
        {
            ResponseId = parsed.Id,
            ModelId = parsed.Model ?? payload.Model,
            FinishReason = MapFinishReason(parsed.StopReason),
        };
        if (parsed.Usage is { } u)
        {
            chatResponse.Usage = new UsageDetails
            {
                InputTokenCount = u.InputTokens,
                OutputTokenCount = u.OutputTokens,
                TotalTokenCount = (u.InputTokens ?? 0) + (u.OutputTokens ?? 0),
            };
        }

        return chatResponse;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var payload = BuildRequest(messages, options, stream: true);
        using var req = CreateHttpRequest(payload);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException(
                $"Anthropic Messages API returned HTTP {(int)resp.StatusCode}: {errBody}",
                null,
                resp.StatusCode);
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        string? responseId = null;
        string modelId = payload.Model;
        long inputTokens = 0;
        long outputTokens = 0;
        var toolBlocks = new Dictionary<int, (string Id, string Name, StringBuilder Json)>();

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!line.StartsWith("data:", StringComparison.Ordinal))
            {
                continue;
            }

            var data = line["data:".Length..].Trim();
            if (data.Length == 0 || string.Equals(data, "[DONE]", StringComparison.Ordinal))
            {
                continue;
            }

            var evt = JsonSerializer.Deserialize(data, AnthropicWireJsonContext.Default.AnthropicStreamEventWire);
            if (evt is null)
            {
                continue;
            }

            switch (evt.Type)
            {
                case "message_start" when evt.Message is { } m:
                    responseId = m.Id;
                    if (!string.IsNullOrWhiteSpace(m.Model)) { modelId = m.Model; }
                    if (m.Usage?.InputTokens is { } inTok) { inputTokens = inTok; }
                    break;

                case "content_block_start" when evt.Index is { } idx && evt.ContentBlock is { Type: "tool_use", Id: { } tid, Name: { } tname }:
                    toolBlocks[idx] = (tid, tname, new StringBuilder());
                    break;

                case "content_block_delta" when evt.Delta is { } delta:
                    if (string.Equals(delta.Type, "text_delta", StringComparison.Ordinal) && !string.IsNullOrEmpty(delta.Text))
                    {
                        yield return new ChatResponseUpdate(ChatRole.Assistant, delta.Text)
                        {
                            ResponseId = responseId,
                            ModelId = modelId,
                        };
                    }
                    else if (string.Equals(delta.Type, "input_json_delta", StringComparison.Ordinal)
                        && evt.Index is { } toolIdx
                        && delta.PartialJson is { } chunk
                        && toolBlocks.TryGetValue(toolIdx, out var tb))
                    {
                        tb.Json.Append(chunk);
                    }
                    break;

                case "content_block_stop" when evt.Index is { } stopIdx && toolBlocks.Remove(stopIdx, out var completedTool):
                    var rawJson = completedTool.Json.Length == 0 ? "{}" : completedTool.Json.ToString();
                    Dictionary<string, object?>? parsedArgs = null;
                    try { parsedArgs = AiToolArgumentsJson.DeserializeObjectMap(rawJson); }
                    catch (JsonException) { parsedArgs = null; }
                    yield return new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent(completedTool.Id, completedTool.Name, parsedArgs)])
                    {
                        ResponseId = responseId,
                        ModelId = modelId,
                    };
                    break;

                case "message_delta":
                    if (evt.Usage?.OutputTokens is { } outTok)
                    {
                        outputTokens = outTok;
                    }
                    var finish = MapFinishReason(evt.Delta?.StopReason);
                    var usageContent = new UsageContent(new UsageDetails
                    {
                        InputTokenCount = inputTokens,
                        OutputTokenCount = outputTokens,
                        TotalTokenCount = inputTokens + outputTokens,
                    });
                    yield return new ChatResponseUpdate(ChatRole.Assistant, [usageContent])
                    {
                        ResponseId = responseId,
                        ModelId = modelId,
                        FinishReason = finish,
                    };
                    break;
            }
        }
    }

    private HttpRequestMessage CreateHttpRequest(AnthropicMessagesRequest payload)
    {
        var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(payload, AnthropicWireJsonContext.Default.AnthropicMessagesRequest);
        var req = new HttpRequestMessage(HttpMethod.Post, _messagesUri)
        {
            Content = new ByteArrayContent(jsonBytes),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
        return req;
    }

    private AnthropicMessagesRequest BuildRequest(IEnumerable<ChatMessage> messages, ChatOptions? options, bool stream)
    {
        var systemParts = new List<string>();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            systemParts.Add(options.Instructions!);
        }

        var wireMessages = new List<AnthropicMessageWire>();
        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.System)
            {
                if (!string.IsNullOrWhiteSpace(msg.Text))
                {
                    systemParts.Add(msg.Text);
                }
                continue;
            }

            var blocks = new List<AnthropicContentBlockWire>();
            string role = msg.Role == ChatRole.Assistant ? "assistant" : "user";

            foreach (var content in msg.Contents)
            {
                switch (content)
                {
                    case TextContent tc when !string.IsNullOrEmpty(tc.Text):
                        blocks.Add(new AnthropicContentBlockWire("text", Text: tc.Text));
                        break;

                    case DataContent dc when dc.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase):
                        blocks.Add(new AnthropicContentBlockWire(
                            "image",
                            Source: new AnthropicImageSourceWire("base64", dc.MediaType, Convert.ToBase64String(dc.Data.Span))));
                        break;

                    case FunctionCallContent fc:
                        var argsJson = AiToolArgumentsJson.SerializeObjectMap(fc.Arguments);
                        using (var doc = JsonDocument.Parse(argsJson))
                        {
                            blocks.Add(new AnthropicContentBlockWire("tool_use", Id: fc.CallId, Name: fc.Name, Input: doc.RootElement.Clone()));
                        }
                        break;

                    case FunctionResultContent fr:
                        role = "user";
                        var resultText = fr.Result switch
                        {
                            null => string.Empty,
                            string s => s,
                            JsonElement je => je.GetRawText(),
                            _ => fr.Result.ToString() ?? string.Empty,
                        };
                        blocks.Add(new AnthropicContentBlockWire(
                            "tool_result",
                            ToolUseId: fr.CallId,
                            ToolResultContent: resultText,
                            IsError: fr.Exception is not null ? true : null));
                        break;
                }
            }

            if (blocks.Count == 0 && !string.IsNullOrEmpty(msg.Text))
            {
                blocks.Add(new AnthropicContentBlockWire("text", Text: msg.Text));
            }

            if (blocks.Count > 0)
            {
                if (wireMessages.Count > 0 && string.Equals(wireMessages[^1].Role, role, StringComparison.Ordinal))
                {
                    var prev = wireMessages[^1];
                    wireMessages[^1] = prev with { Content = [.. prev.Content, .. blocks] };
                }
                else
                {
                    wireMessages.Add(new AnthropicMessageWire(role, [.. blocks]));
                }
            }
        }

        if (wireMessages.Count == 0)
        {
            wireMessages.Add(new AnthropicMessageWire("user", [new AnthropicContentBlockWire("text", Text: " ")]));
        }

        List<AnthropicToolWire>? wireTools = null;
        if (options?.Tools is { Count: > 0 } tools)
        {
            wireTools = [];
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
        }

        return new AnthropicMessagesRequest(
            Model: string.IsNullOrWhiteSpace(options?.ModelId) ? _defaultModel : options!.ModelId!,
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

    private static ChatFinishReason? MapFinishReason(string? stopReason)
        => stopReason switch
        {
            "end_turn" or "stop_sequence" => ChatFinishReason.Stop,
            "max_tokens" => ChatFinishReason.Length,
            "tool_use" => ChatFinishReason.ToolCalls,
            _ => null,
        };

    private static JsonElement ParseStaticJson(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        return doc.RootElement.Clone();
    }
}
