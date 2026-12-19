using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Invocation;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Sandbox;

public sealed partial class IntoChatClient
{
    internal sealed class SandboxInvocationSink(IntoChatClient client) : IInvocationSink
    {
        public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        {
            var payload = BuildRequest(target, call);
            using var response = await client.SendKernelPostAsync(
                "/edge/sandbox/invoke",
                payload,
                SandboxWireJsonContext.Default.SandboxInvokeRequest,
                HttpCompletionOption.ResponseContentRead,
                acceptMediaType: null,
                cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "/edge/sandbox/invoke", cancellationToken, client._logger).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return ParseInvokeResponse(body);
        }

        public Task Post(NeuronId target, RuntimeInvocation call) => Invoke(target, call, CancellationToken.None);

        public async IAsyncEnumerable<JsonElement> Stream(
            NeuronId target,
            RuntimeInvocation call,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var payload = BuildRequest(target, call);
            using var response = await client.SendKernelPostAsync(
                "/edge/sandbox/invoke",
                payload,
                SandboxWireJsonContext.Default.SandboxInvokeRequest,
                HttpCompletionOption.ResponseHeadersRead,
                "application/x-ndjson",
                cancellationToken).ConfigureAwait(false);
            await EnsureSuccessAsync(response, "/edge/sandbox/invoke", cancellationToken, client._logger).ConfigureAwait(false);
            if (string.Equals(response.Content.Headers.ContentType?.MediaType, "application/x-ndjson", StringComparison.OrdinalIgnoreCase))
            {
                await foreach (var item in ReadNdjsonStreamAsync(response, cancellationToken).ConfigureAwait(false))
                {
                    yield return item;
                }

                yield break;
            }

            foreach (var item in await ReadSinglePayloadItemsAsync(response, cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }

        private static SandboxInvokeRequest BuildRequest(NeuronId target, RuntimeInvocation call)
        {
            ArgumentNullException.ThrowIfNull(call);
            var slot = string.Equals(target.Key, DefaultSlotKey, StringComparison.Ordinal) ? null : target.Key;
            var argsJson = JsonSerializer.Serialize(call.Arguments, JsonOptions);
            return new SandboxInvokeRequest(call.Contract, call.Method, slot, argsJson);
        }

        private static async IAsyncEnumerable<JsonElement> ReadNdjsonStreamAsync(
            HttpResponseMessage response,
            [EnumeratorCancellation] CancellationToken ct)
        {
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    yield break;
                }

                if (!string.IsNullOrWhiteSpace(line))
                {
                    yield return ParseNdjsonLine(line);
                }
            }
        }

        private static JsonElement ParseNdjsonLine(string line)
        {
            using var itemDoc = JsonDocument.Parse(line);
            if (itemDoc.RootElement.ValueKind == JsonValueKind.Object
                && itemDoc.RootElement.TryGetProperty("error", out var streamError)
                && streamError.ValueKind == JsonValueKind.String
                && itemDoc.RootElement.EnumerateObject().Count() == 1)
            {
                throw new InvalidOperationException(streamError.GetString());
            }

            return itemDoc.RootElement.Clone();
        }

        private static async Task<List<JsonElement>> ReadSinglePayloadItemsAsync(HttpResponseMessage response, CancellationToken ct)
        {
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var items = new List<JsonElement>();
            if (ParseInvokeResponse(body) is not { } parsed)
            {
                return items;
            }

            if (parsed.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in parsed.EnumerateArray())
                {
                    items.Add(item.Clone());
                }
            }
            else
            {
                items.Add(parsed);
            }

            return items;
        }

        private static JsonElement? ParseInvokeResponse(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return doc.RootElement.Clone();
            }

            if (doc.RootElement.TryGetProperty("error", out var errorElement)
                && errorElement.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(errorElement.GetString()))
            {
                throw new InvalidOperationException(errorElement.GetString());
            }

            return doc.RootElement.TryGetProperty("resultJson", out var resultElement)
                ? ReadResultJsonElement(resultElement)
                : doc.RootElement.Clone();
        }

        private static JsonElement? ReadResultJsonElement(JsonElement resultElement)
        {
            var resultJson = resultElement.ValueKind == JsonValueKind.String
                ? resultElement.GetString()
                : (resultElement.ValueKind == JsonValueKind.Null ? null : resultElement.GetRawText());
            if (string.IsNullOrWhiteSpace(resultJson))
            {
                return null;
            }

            using var resultDoc = JsonDocument.Parse(resultJson);
            return resultDoc.RootElement.Clone();
        }
    }
}
