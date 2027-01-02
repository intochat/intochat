using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace IntoChat.Software.Assistant.Internal.Providers;

/// <summary>
/// Translates OpenAI-extension SSE <c>delta.reasoning</c> / <c>delta.reasoning_content</c> fields
/// (emitted by vLLM / DeepSeek-V4) into inline <c>&lt;think&gt;...&lt;/think&gt;</c> text deltas so
/// <see cref="ReasoningStreamSanitizerChatClient"/> emits native <c>TextReasoningContent</c> updates
/// while keeping Spark's own wire schema standard OpenAI-compatible.
/// </summary>
internal sealed class ReasoningSseAdapterHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.Content.Headers.ContentType?.MediaType is not { } mediaType
            || !string.Equals(mediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase))
        {
            return response;
        }

        var innerStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var originalHeaders = response.Content.Headers;
        var adapted = new ReasoningSseStream(innerStream);
        var nextContent = new StreamContent(adapted);
        foreach (var header in originalHeaders)
        {
            if (!string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                _ = nextContent.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        nextContent.Headers.ContentType ??= new MediaTypeHeaderValue("text/event-stream");
        response.Content = nextContent;
        return response;
    }

    private sealed class ReasoningSseStream(Stream inner) : Stream
    {
        private readonly Stream _inner = inner;
        private readonly StreamReader _reader = new(inner, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        private readonly MemoryStream _outBuf = new();
        private bool _inReasoning;
        private bool _eof;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count)
            => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            while (_outBuf.Position >= _outBuf.Length)
            {
                if (_eof)
                {
                    return 0;
                }

                var line = await _reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    _eof = true;
                    return 0;
                }

                _outBuf.SetLength(0);
                _outBuf.Position = 0;
                var rewritten = TransformLine(line, ref _inReasoning);
                var bytes = Encoding.UTF8.GetBytes(rewritten + "\n");
                _outBuf.Write(bytes, 0, bytes.Length);
                _outBuf.Position = 0;
            }

            var remaining = (int)(_outBuf.Length - _outBuf.Position);
            var toCopy = Math.Min(buffer.Length, remaining);
            _ = _outBuf.Read(buffer.Span[..toCopy]);
            return toCopy;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _reader.Dispose();
                _inner.Dispose();
                _outBuf.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            _reader.Dispose();
            await _inner.DisposeAsync().ConfigureAwait(false);
            await _outBuf.DisposeAsync().ConfigureAwait(false);
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }

    internal static string TransformLine(string line, ref bool inReasoning)
    {
        if (!line.StartsWith("data: ", StringComparison.Ordinal))
        {
            return line;
        }

        var payload = line[6..];
        if (payload == "[DONE]" || (!inReasoning && !payload.Contains("\"reasoning", StringComparison.Ordinal)))
        {
            return line;
        }

        try
        {
            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0)
            {
                return line;
            }

            var choice0 = choices[0];
            if (!choice0.TryGetProperty("delta", out var delta) || delta.ValueKind != JsonValueKind.Object)
            {
                return line;
            }

            var reasoning = TryGetString(delta, "reasoning") ?? TryGetString(delta, "reasoning_content");
            var content = TryGetString(delta, "content");
            var hasToolCalls = delta.TryGetProperty("tool_calls", out _);
            var hasFinish = choice0.TryGetProperty("finish_reason", out var fr) && fr.ValueKind == JsonValueKind.String;

            if (string.IsNullOrEmpty(reasoning) && !inReasoning)
            {
                return line;
            }

            string? injectedContent = null;
            if (!string.IsNullOrEmpty(reasoning))
            {
                var prefix = inReasoning ? string.Empty : "<think>";
                inReasoning = true;
                injectedContent = string.IsNullOrEmpty(content)
                    ? prefix + reasoning
                    : prefix + reasoning + "</think>" + content;
                if (!string.IsNullOrEmpty(content))
                {
                    inReasoning = false;
                }
            }
            else if (inReasoning && (!string.IsNullOrEmpty(content) || hasToolCalls || hasFinish))
            {
                inReasoning = false;
                injectedContent = "</think>" + (content ?? string.Empty);
            }

            if (injectedContent is null)
            {
                return line;
            }

            using var ms = new MemoryStream();
            using var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            writer.WriteStartObject();
            foreach (var prop in root.EnumerateObject())
            {
                if (!prop.NameEquals("choices"))
                {
                    prop.WriteTo(writer);
                    continue;
                }

                writer.WritePropertyName("choices");
                writer.WriteStartArray();
                for (var i = 0; i < choices.GetArrayLength(); i++)
                {
                    if (i != 0)
                    {
                        choices[i].WriteTo(writer);
                        continue;
                    }

                    writer.WriteStartObject();
                    foreach (var cp in choice0.EnumerateObject())
                    {
                        if (!cp.NameEquals("delta"))
                        {
                            cp.WriteTo(writer);
                            continue;
                        }

                        writer.WritePropertyName("delta");
                        writer.WriteStartObject();
                        var wroteContent = false;
                        foreach (var dp in delta.EnumerateObject())
                        {
                            if (dp.NameEquals("content"))
                            {
                                writer.WriteString("content", injectedContent);
                                wroteContent = true;
                            }
                            else
                            {
                                dp.WriteTo(writer);
                            }
                        }

                        if (!wroteContent)
                        {
                            writer.WriteString("content", injectedContent);
                        }

                        writer.WriteEndObject();
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.Flush();
            return "data: " + Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (JsonException)
        {
            return line;
        }
    }

    private static string? TryGetString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
}
