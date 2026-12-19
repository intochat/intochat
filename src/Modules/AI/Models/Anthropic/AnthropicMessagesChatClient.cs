using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models.Anthropic;

public sealed class AnthropicMessagesChatClient : IChatClient
{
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
        var path = trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? trimmed + "/messages" : trimmed + "/v1/messages";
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
        var payload = AnthropicRequestBuilder.Build(_defaultModel, messages, options, stream: false);
        using var req = AnthropicRequestBuilder.CreateHttpRequest(_messagesUri, _apiKey, payload);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var bodyBytes = await resp.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"Anthropic Messages API returned HTTP {(int)resp.StatusCode}: {Encoding.UTF8.GetString(bodyBytes)}", null, resp.StatusCode);
        }

        var parsed = JsonSerializer.Deserialize(bodyBytes, AnthropicWireJsonContext.Default.AnthropicMessagesResponse)
            ?? throw new JsonException("Anthropic returned an empty JSON response.");
        return ToChatResponse(parsed, payload.Model);
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var payload = AnthropicRequestBuilder.Build(_defaultModel, messages, options, stream: true);
        using var req = AnthropicRequestBuilder.CreateHttpRequest(_messagesUri, _apiKey, payload);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            var errBody = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            throw new HttpRequestException($"Anthropic Messages API returned HTTP {(int)resp.StatusCode}: {errBody}", null, resp.StatusCode);
        }

        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var state = new StreamAccumulator(payload.Model);

        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null) { break; }
            if (ProcessSseLine(line, state) is { } update)
            {
                yield return update;
            }
        }
    }

    private static ChatResponse ToChatResponse(AnthropicMessagesResponse parsed, string fallbackModel)
    {
        var contents = new List<AIContent>();
        foreach (var block in parsed.Content ?? [])
        {
            if (string.Equals(block.Type, "text", StringComparison.Ordinal) && block.Text is not null) { contents.Add(new TextContent(block.Text)); }
            else if (string.Equals(block.Type, "tool_use", StringComparison.Ordinal) && block.Id is not null && block.Name is not null)
            {
                var args = block.Input is { } inputElem ? AiToolArgumentsJson.DeserializeObjectMap(inputElem.GetRawText()) : null;
                contents.Add(new FunctionCallContent(block.Id, block.Name, args));
            }
        }

        var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, contents))
        { ResponseId = parsed.Id, ModelId = parsed.Model ?? fallbackModel, FinishReason = AnthropicRequestBuilder.MapFinishReason(parsed.StopReason) };
        if (parsed.Usage is { } u)
        {
            response.Usage = new UsageDetails { InputTokenCount = u.InputTokens, OutputTokenCount = u.OutputTokens, TotalTokenCount = (u.InputTokens ?? 0) + (u.OutputTokens ?? 0) };
        }

        return response;
    }

    private static ChatResponseUpdate? ProcessSseLine(string line, StreamAccumulator state)
    {
        if (!line.StartsWith("data:", StringComparison.Ordinal)) { return null; }
        var data = line["data:".Length..].Trim();
        if (data.Length == 0 || string.Equals(data, "[DONE]", StringComparison.Ordinal)) { return null; }

        var evt = JsonSerializer.Deserialize(data, AnthropicWireJsonContext.Default.AnthropicStreamEventWire);
        return evt is null ? null : ApplyStreamEvent(evt, state);
    }

    private static ChatResponseUpdate? ApplyStreamEvent(AnthropicStreamEventWire evt, StreamAccumulator state) => evt.Type switch
    {
        "message_start" when evt.Message is { } m => state.OnMessageStart(m),
        "content_block_start" when evt.Index is { } idx && evt.ContentBlock is { Type: "tool_use", Id: { } tid, Name: { } tname }
            => state.OnToolStart(idx, tid, tname),
        "content_block_delta" when evt.Delta is { } delta => state.OnDelta(evt.Index, delta),
        "content_block_stop" when evt.Index is { } stopIdx => state.OnToolStop(stopIdx),
        "message_delta" => state.OnMessageDelta(evt),
        _ => null,
    };

    private sealed class StreamAccumulator(string initialModel)
    {
        private readonly Dictionary<int, (string Id, string Name, StringBuilder Json)> _toolBlocks = [];
        private string? _responseId;
        private string _modelId = initialModel;
        private long _inputTokens;
        private long _outputTokens;

        public ChatResponseUpdate? OnMessageStart(AnthropicMessagesResponse m)
        {
            _responseId = m.Id;
            if (!string.IsNullOrWhiteSpace(m.Model)) { _modelId = m.Model; }
            if (m.Usage?.InputTokens is { } inTok) { _inputTokens = inTok; }
            return null;
        }

        public ChatResponseUpdate? OnToolStart(int idx, string id, string name)
        {
            _toolBlocks[idx] = (id, name, new StringBuilder());
            return null;
        }

        public ChatResponseUpdate? OnDelta(int? index, AnthropicStreamDeltaWire delta)
        {
            if (string.Equals(delta.Type, "text_delta", StringComparison.Ordinal) && !string.IsNullOrEmpty(delta.Text))
            {
                return new ChatResponseUpdate(ChatRole.Assistant, delta.Text) { ResponseId = _responseId, ModelId = _modelId };
            }

            if (string.Equals(delta.Type, "input_json_delta", StringComparison.Ordinal)
                && index is { } toolIdx
                && delta.PartialJson is { } chunk
                && _toolBlocks.TryGetValue(toolIdx, out var tb))
            {
                tb.Json.Append(chunk);
            }

            return null;
        }

        public ChatResponseUpdate? OnToolStop(int stopIdx)
        {
            if (!_toolBlocks.Remove(stopIdx, out var completed)) { return null; }
            var rawJson = completed.Json.Length == 0 ? "{}" : completed.Json.ToString();
            Dictionary<string, object?>? parsedArgs = null;
            try { parsedArgs = AiToolArgumentsJson.DeserializeObjectMap(rawJson); }
            catch (JsonException) { parsedArgs = null; }
            return new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent(completed.Id, completed.Name, parsedArgs)])
            {
                ResponseId = _responseId,
                ModelId = _modelId,
            };
        }

        public ChatResponseUpdate OnMessageDelta(AnthropicStreamEventWire evt)
        {
            if (evt.Usage?.OutputTokens is { } outTok) { _outputTokens = outTok; }
            var usage = new UsageContent(new UsageDetails
            {
                InputTokenCount = _inputTokens,
                OutputTokenCount = _outputTokens,
                TotalTokenCount = _inputTokens + _outputTokens,
            });
            return new ChatResponseUpdate(ChatRole.Assistant, [usage])
            {
                ResponseId = _responseId,
                ModelId = _modelId,
                FinishReason = AnthropicRequestBuilder.MapFinishReason(evt.Delta?.StopReason),
            };
        }
    }
}
