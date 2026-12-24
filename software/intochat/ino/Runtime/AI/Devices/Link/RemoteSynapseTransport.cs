using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Link;

internal sealed class RemoteSynapseWorker(CloudClient cloud, IEnumerable<IRemoteSynapseHandler> handlers, ILogger logger)
{
    private readonly Dictionary<string, IRemoteSynapseHandler> _handlers = handlers.ToDictionary(static h => h.Capability, StringComparer.Ordinal);

    public IReadOnlyCollection<string> Capabilities => _handlers.Keys;

    public async Task ExecuteAsync(RemoteSynapseCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        _handlers.TryGetValue(call.Capability, out var handler);
        if (handler is null) { logger.LogInformation("Refused tunnel call {CallId}: capability '{Capability}' is not served by this PC.", call.CallId, call.Capability); }

        if (!call.Streaming)
        {
            await ExecuteUnaryAsync(call, handler, ct).ConfigureAwait(false);
            return;
        }

        await ExecuteStreamAsync(call, handler, ct).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Tunnel RPC dispatcher converts handler fault into RemoteSynapseResult error response.")]
    private async Task ExecuteUnaryAsync(RemoteSynapseCall call, IRemoteSynapseHandler? handler, CancellationToken ct)
    {
        var unsupported = $"unsupported-capability: '{call.Capability}' is not served by this PC.";
        RemoteSynapseResult result;
        try
        {
            result = handler is null
                ? new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, unsupported)
                : new RemoteSynapseResult(call.CallId, Ok: true, await handler.CallAsync(call.PayloadJson, ct).ConfigureAwait(false), Error: null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception error)
        {
            logger.LogWarning(error, "Tunnel call {CallId} ({Capability}) failed with {ErrorType}.", call.CallId, call.Capability, error.GetType().Name);
            result = new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, error.Message);
        }

        if (!await cloud.ReportTunnelResultAsync(result, ct).ConfigureAwait(false))
        {
            logger.LogInformation("Relay no longer holds tunnel call {CallId}; its result was dropped.", call.CallId);
        }
    }

    private async Task ExecuteStreamAsync(RemoteSynapseCall call, IRemoteSynapseHandler? handler, CancellationToken ct)
    {
        using var content = new NdjsonPushContent<RemoteSynapseChunk>(
            DeviceWireJson.Default.RemoteSynapseChunk,
            (write, token) => PushFramesAsync(call, handler, write, token));
        if (!await cloud.StreamTunnelAsync(call.CallId, content, ct).ConfigureAwait(false))
        {
            logger.LogInformation("Relay no longer holds tunnel call {CallId}; its stream was dropped.", call.CallId);
        }
    }

    private async Task PushFramesAsync(RemoteSynapseCall call, IRemoteSynapseHandler? handler, Func<RemoteSynapseChunk, CancellationToken, Task> write, CancellationToken token)
    {
        long seq = 0;
        string? error = handler is null ? $"unsupported-capability: '{call.Capability}' is not served by this PC." : null;
        if (handler is not null)
        {
            await using var frames = handler.StreamAsync(call.PayloadJson, token).GetAsyncEnumerator(token);
            while (true)
            {
                var (moved, frame, failure) = await TryReadFrameAsync(frames, call, token).ConfigureAwait(false);
                if (failure is not null) { error = failure; break; }
                if (!moved) { break; }
                await write(new RemoteSynapseChunk(call.CallId, seq++, frame.PayloadJson, frame.Done, Error: null), token).ConfigureAwait(false);
                if (frame.Done) { return; }
            }
        }

        await write(new RemoteSynapseChunk(call.CallId, seq, PayloadJson: null, Done: true, error), token).ConfigureAwait(false);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Tunnel stream reader converts handler fault into terminal error chunk.")]
    private async Task<(bool Moved, RemoteSynapseFrame Frame, string? Failure)> TryReadFrameAsync(
        IAsyncEnumerator<RemoteSynapseFrame> frames,
        RemoteSynapseCall call,
        CancellationToken token)
    {
        try
        {
            return await frames.MoveNextAsync().ConfigureAwait(false)
                ? (true, frames.Current, null)
                : (false, default, null);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception failure)
        {
            logger.LogWarning(failure, "Tunnel call {CallId} ({Capability}) failed with {ErrorType}.", call.CallId, call.Capability, failure.GetType().Name);
            return (false, default, failure.Message);
        }
    }
}

internal sealed class NdjsonPushContent<T> : HttpContent
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<Func<T, CancellationToken, Task>, CancellationToken, Task> _producer;

    public NdjsonPushContent(JsonTypeInfo<T> typeInfo, Func<Func<T, CancellationToken, Task>, CancellationToken, Task> producer)
    {
        _typeInfo = typeInfo;
        _producer = producer;
        Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson") { CharSet = "utf-8" };
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 1024, leaveOpen: true);
        await _producer(async (chunk, ct) =>
        {
            await writer.WriteAsync(JsonSerializer.Serialize(chunk, _typeInfo).AsMemory(), ct).ConfigureAwait(false);
            await writer.WriteAsync('\n').ConfigureAwait(false);
            await writer.FlushAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = -1;
        return false;
    }
}
