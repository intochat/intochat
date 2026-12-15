using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Devices.Link;

// One payload a handler answers a streaming call with; Done marks the terminal one.
internal readonly record struct RemoteSynapseFrame(string PayloadJson, bool Done);

// Serves one RemoteSynapseCapabilities id on this PC. Payloads are the capability's own wire records as JSON text.
internal interface IRemoteSynapseHandler
{
    string Capability { get; }

    Task<string> CallAsync(string payloadJson, CancellationToken ct);

    IAsyncEnumerable<RemoteSynapseFrame> StreamAsync(string payloadJson, CancellationToken ct);
}

// A capability served by typed records. It refuses fail-closed before running, turns every execution failure or timeout
// into the capability's own failure record, and always ends a stream with exactly one terminal chunk.
internal abstract class RemoteSynapseHandler<TRequest, TResult, TChunk>(ILogger logger, TimeProvider clock) : IRemoteSynapseHandler
    where TRequest : class
    where TResult : class
{
    public abstract string Capability { get; }

    protected ILogger Logger => logger;

    protected abstract JsonTypeInfo<TRequest> RequestJson { get; }

    protected abstract JsonTypeInfo<TResult> ResultJson { get; }

    protected abstract JsonTypeInfo<TChunk> ChunkJson { get; }

    protected abstract string JobId(TRequest request);

    // Why this PC refuses the request now (consent off, model not ready, missing approval), or null to run it.
    protected virtual string? Refusal(TRequest request) => null;

    protected abstract Task<TResult> RunAsync(TRequest request, CancellationToken ct);

    // A capability without incremental output answers its unary result as the one terminal chunk.
    protected virtual async IAsyncEnumerable<TChunk> RunStreamingAsync(TRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return Terminal(await RunAsync(request, ct).ConfigureAwait(false), null);
    }

    protected abstract TResult Failure(TRequest request, string error);

    protected abstract TChunk Terminal(TResult result, string? error);

    protected abstract bool IsDone(TChunk chunk);

    protected abstract TResult? ResultOf(TChunk chunk);

    protected abstract string? ErrorOf(TChunk chunk);

    // The answer for a stream that ended without a terminal chunk.
    protected virtual TResult Unterminated(TRequest request, string? lastError)
        => Failure(request, lastError ?? "Streaming execution completed without a terminal result.");

    protected virtual TResult StampResult(TResult result) => result;

    protected virtual TChunk StampChunk(TChunk chunk) => chunk;

    // How long one execution may run; null runs until the call is cancelled.
    protected virtual TimeSpan? Budget(TRequest request) => null;

    protected virtual string TimeoutMessage(TRequest request) => "Job execution timed out.";

    public async Task<string> CallAsync(string payloadJson, CancellationToken ct)
    {
        var request = Parse(payloadJson);
        return JsonSerializer.Serialize(await AnswerAsync(request, ct).ConfigureAwait(false), ResultJson);
    }

    public async IAsyncEnumerable<RemoteSynapseFrame> StreamAsync(string payloadJson, [EnumeratorCancellation] CancellationToken ct)
    {
        var request = Parse(payloadJson);
        if (Refused(request) is { } refusal)
        {
            yield return Frame(Terminal(Failure(request, refusal), null), done: true);
            yield break;
        }

        using var timeout = Budget(request) is { } budget ? new CancellationTokenSource(budget, clock) : null;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout?.Token ?? CancellationToken.None);
        TResult? captured = null;
        string? lastError = null;
        string? failure = null;
        IAsyncEnumerator<TChunk>? chunks = null;
        try
        {
            chunks = RunStreamingAsync(request, job.Token).GetAsyncEnumerator(job.Token);
            while (true)
            {
                TChunk chunk;
                try
                {
                    if (!await chunks.MoveNextAsync().ConfigureAwait(false))
                    {
                        break;
                    }

                    chunk = StampChunk(chunks.Current);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    logger.LogWarning("{Capability} job {JobId} timed out.", Capability, JobId(request));
                    failure = TimeoutMessage(request);
                    break;
                }
                catch (Exception error)
                {
                    logger.LogWarning(error, "{Capability} job {JobId} failed with {ErrorType}.", Capability, JobId(request), error.GetType().Name);
                    failure = error.Message;
                    break;
                }

                captured = ResultOf(chunk) ?? captured;
                lastError = ErrorOf(chunk) is { } chunkError && !string.IsNullOrWhiteSpace(chunkError) ? chunkError : lastError;
                var done = IsDone(chunk);
                yield return Frame(chunk, done);
                if (done)
                {
                    yield break;
                }
            }
        }
        finally
        {
            if (chunks is not null)
            {
                await chunks.DisposeAsync().ConfigureAwait(false);
            }
        }

        yield return failure is not null
            ? Frame(Terminal(Failure(request, failure), failure), done: true)
            : Frame(Terminal(captured ?? Unterminated(request, lastError), null), done: true);
    }

    private async Task<TResult> AnswerAsync(TRequest request, CancellationToken ct)
    {
        if (Refused(request) is { } refusal)
        {
            return Failure(request, refusal);
        }

        using var timeout = Budget(request) is { } budget ? new CancellationTokenSource(budget, clock) : null;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout?.Token ?? CancellationToken.None);
        try
        {
            return StampResult(await RunAsync(request, job.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("{Capability} job {JobId} timed out.", Capability, JobId(request));
            return Failure(request, $"timeout: {TimeoutMessage(request)}");
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "{Capability} job {JobId} failed with {ErrorType}.", Capability, JobId(request), error.GetType().Name);
            return Failure(request, error.Message);
        }
    }

    private string? Refused(TRequest request)
    {
        var refusal = Refusal(request);
        if (refusal is not null)
        {
            logger.LogInformation("Refused {Capability} job {JobId}: {Refusal}.", Capability, JobId(request), refusal);
        }

        return refusal;
    }

    private TRequest Parse(string payloadJson)
        => JsonSerializer.Deserialize(payloadJson, RequestJson)
            ?? throw new InvalidDataException($"The {Capability} call carried no request.");

    private RemoteSynapseFrame Frame(TChunk chunk, bool done) => new(JsonSerializer.Serialize(chunk, ChunkJson), done);
}

// The PC end of the tunnel: answers one RemoteSynapseCall through the handler its capability names, unary on the result
// route or as an NDJSON RemoteSynapseChunk stream that always ends with one Done chunk.
internal sealed class RemoteSynapseWorker(CloudClient cloud, IEnumerable<IRemoteSynapseHandler> handlers, ILogger logger)
{
    private readonly Dictionary<string, IRemoteSynapseHandler> _handlers = handlers.ToDictionary(static h => h.Capability, StringComparer.Ordinal);

    public IReadOnlyCollection<string> Capabilities => _handlers.Keys;

    public async Task ExecuteAsync(RemoteSynapseCall call, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(call);
        _handlers.TryGetValue(call.Capability, out var handler);
        if (handler is null)
        {
            logger.LogInformation("Refused tunnel call {CallId}: capability '{Capability}' is not served by this PC.", call.CallId, call.Capability);
        }

        var unsupported = $"unsupported-capability: '{call.Capability}' is not served by this PC.";
        if (!call.Streaming)
        {
            RemoteSynapseResult result;
            try
            {
                result = handler is null
                    ? new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, unsupported)
                    : new RemoteSynapseResult(call.CallId, Ok: true, await handler.CallAsync(call.PayloadJson, ct).ConfigureAwait(false), Error: null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Tunnel call {CallId} ({Capability}) failed with {ErrorType}.", call.CallId, call.Capability, error.GetType().Name);
                result = new RemoteSynapseResult(call.CallId, Ok: false, PayloadJson: null, error.Message);
            }

            if (!await cloud.ReportTunnelResultAsync(result, ct).ConfigureAwait(false))
            {
                logger.LogInformation("Relay no longer holds tunnel call {CallId}; its result was dropped.", call.CallId);
            }

            return;
        }

        using var content = new NdjsonPushContent<RemoteSynapseChunk>(
            DeviceWireJson.Default.RemoteSynapseChunk,
            async (write, token) =>
            {
                long seq = 0;
                string? error = handler is null ? unsupported : null;
                if (handler is not null)
                {
                    await using var frames = handler.StreamAsync(call.PayloadJson, token).GetAsyncEnumerator(token);
                    while (true)
                    {
                        RemoteSynapseFrame frame;
                        try
                        {
                            if (!await frames.MoveNextAsync().ConfigureAwait(false))
                            {
                                break;
                            }

                            frame = frames.Current;
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception failure)
                        {
                            logger.LogWarning(failure, "Tunnel call {CallId} ({Capability}) failed with {ErrorType}.", call.CallId, call.Capability, failure.GetType().Name);
                            error = failure.Message;
                            break;
                        }

                        // Outside the handler's catch so a transport write failure propagates as one.
                        await write(new RemoteSynapseChunk(call.CallId, seq++, frame.PayloadJson, frame.Done, Error: null), token).ConfigureAwait(false);
                        if (frame.Done)
                        {
                            return;
                        }
                    }
                }

                await write(new RemoteSynapseChunk(call.CallId, seq, PayloadJson: null, Done: true, error), token).ConfigureAwait(false);
            });

        if (!await cloud.StreamTunnelAsync(call.CallId, content, ct).ConfigureAwait(false))
        {
            logger.LogInformation("Relay no longer holds tunnel call {CallId}; its stream was dropped.", call.CallId);
        }
    }
}

internal sealed class NdjsonPushContent<T> : HttpContent
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly JsonTypeInfo<T> _typeInfo;
    private readonly Func<Func<T, CancellationToken, Task>, CancellationToken, Task> _producer;

    public NdjsonPushContent(
        JsonTypeInfo<T> typeInfo,
        Func<Func<T, CancellationToken, Task>, CancellationToken, Task> producer)
    {
        _typeInfo = typeInfo;
        _producer = producer;
        Headers.ContentType = new MediaTypeHeaderValue("application/x-ndjson") { CharSet = "utf-8" };
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        => SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(stream, Utf8NoBom, bufferSize: 1024, leaveOpen: true);
        await _producer(async (chunk, ct) =>
        {
            var line = JsonSerializer.Serialize(chunk, _typeInfo);
            await writer.WriteAsync(line.AsMemory(), ct).ConfigureAwait(false);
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
