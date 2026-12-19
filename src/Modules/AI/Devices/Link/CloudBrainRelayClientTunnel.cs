using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using DigitalBrain;

namespace IntoChat.OS.Modules.Devices.Link;

internal sealed partial class CloudBrainRelayClient
{
    private async Task<RemoteSynapseChunk> ReadSingleRefusalChunkAsync(HttpResponseMessage response, RemoteSynapseCall call, CancellationToken ct)
    {
        var body = await ReadBoundedBodyAsync(response, ct).ConfigureAwait(false);
        var result = string.IsNullOrWhiteSpace(body) ? null : JsonSerializer.Deserialize(body, DeviceWireJson.Default.RemoteSynapseResult);
        var error = body is null
            ? SizeLimitError(call, "response")
            : result is { Ok: true } ? result.Error : result?.Error ?? "relay-refused";
        return new RemoteSynapseChunk(call.CallId, Seq: 0, result?.PayloadJson, Done: true, error);
    }

    private async IAsyncEnumerable<RemoteSynapseChunk> ReadStreamChunksAsync(
        HttpResponseMessage response,
        RemoteSynapseCall call,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[8192];
        using var lineBuffer = new MemoryStream(capacity: 4096);
        var lines = new List<string>();
        long totalBytesRead = 0;
        long seq = 0;

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, ct).ConfigureAwait(false);
            totalBytesRead += bytesRead;
            var limitError = totalBytesRead > MaxStreamBytes ? SizeLimitError(call, "stream") : SplitLines(buffer, bytesRead, lineBuffer, lines, call);
            if (bytesRead == 0 && lineBuffer.Length > 0)
            {
                lines.Add(Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length));
                lineBuffer.SetLength(0);
            }

            foreach (var chunk in ParseNonEmptyChunks(lines))
            {
                seq = chunk.Seq;
                yield return chunk;
                if (chunk.Done) { yield break; }
            }

            lines.Clear();
            if (limitError is not null)
            {
                yield return new RemoteSynapseChunk(call.CallId, seq + 1, PayloadJson: null, Done: true, limitError);
                yield break;
            }

            if (bytesRead == 0) { yield break; }
        }
    }

    private static List<RemoteSynapseChunk> ParseNonEmptyChunks(List<string> lines)
    {
        var parsed = new List<RemoteSynapseChunk>(lines.Count);
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) { continue; }
            parsed.Add(JsonSerializer.Deserialize(line.Trim(), DeviceWireJson.Default.RemoteSynapseChunk)
                ?? throw new InvalidDataException("Cloud returned an empty tunnel chunk."));
        }

        return parsed;
    }

    private static string? SplitLines(byte[] buffer, int bytesRead, MemoryStream lineBuffer, List<string> lines, RemoteSynapseCall call)
    {
        var lineLimitError = $"stream-line-limit-exceeded: Connected PC {call.Capability} NDJSON line exceeded 4 MiB cap.";
        var segmentStart = 0;
        for (var i = 0; i < bytesRead; i++)
        {
            if (buffer[i] != (byte)'\n') { continue; }
            var chunkLen = i - segmentStart;
            if (lineBuffer.Length + chunkLen > MaxStreamLineBytes) { return lineLimitError; }
            lineBuffer.Write(buffer, segmentStart, chunkLen);
            lines.Add(Encoding.UTF8.GetString(lineBuffer.GetBuffer(), 0, (int)lineBuffer.Length));
            lineBuffer.SetLength(0);
            segmentStart = i + 1;
        }

        var remaining = bytesRead - segmentStart;
        if (lineBuffer.Length + remaining > MaxStreamLineBytes) { return lineLimitError; }
        lineBuffer.Write(buffer, segmentStart, remaining);
        return null;
    }

    private static string SizeLimitError(RemoteSynapseCall call, string what)
        => $"stream-size-limit-exceeded: Connected PC {call.Capability} {what} exceeded 16 MiB cap.";

    private async Task<HttpResponseMessage> DispatchAsync(BrainId brain, RemoteSynapseCall call, CancellationToken ct)
    {
        var response = await SendRelayAsync(brain.Value, HttpMethod.Post, DeviceRoutes.TunnelDispatch, SerializeJson(call, DeviceWireJson.Default.RemoteSynapseCall), ct, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (IsUnavailableStatus(response.StatusCode))
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new DeviceUnavailableException($"relay-{status}");
        }

        if (!response.IsSuccessStatusCode) { using (response) { response.EnsureSuccessStatusCode(); } }
        return response;
    }

    private async Task<string?> ReadBoundedBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var body = new MemoryStream();
        var buffer = new byte[8192];

        while (true)
        {
            var bytesRead = await ReadWithinIdleAsync(stream, buffer, ct).ConfigureAwait(false);
            if (bytesRead == 0) { break; }
            if (body.Length + bytesRead > MaxStreamBytes) { return null; }
            body.Write(buffer, 0, bytesRead);
        }

        return Encoding.UTF8.GetString(body.GetBuffer(), 0, (int)body.Length);
    }

    private async Task<int> ReadWithinIdleAsync(Stream stream, byte[] buffer, CancellationToken budgetCt)
    {
        using var idleTimeoutCts = new CancellationTokenSource(_streamIdleTimeout, _clock);
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(budgetCt, idleTimeoutCts.Token);
        return await stream.ReadAsync(buffer.AsMemory(), readCts.Token).ConfigureAwait(false);
    }
}
