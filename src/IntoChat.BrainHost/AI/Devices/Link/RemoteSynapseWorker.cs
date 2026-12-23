using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Link;

internal readonly record struct RemoteSynapseFrame(string PayloadJson, bool Done);

internal interface IRemoteSynapseHandler
{
    string Capability { get; }
    Task<string> CallAsync(string payloadJson, CancellationToken ct);
    IAsyncEnumerable<RemoteSynapseFrame> StreamAsync(string payloadJson, CancellationToken ct);
}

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
    protected virtual string? Refusal(TRequest request) => null;
    protected abstract Task<TResult> RunAsync(TRequest request, CancellationToken ct);

    protected virtual async IAsyncEnumerable<TChunk> RunStreamingAsync(TRequest request, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return Terminal(await RunAsync(request, ct).ConfigureAwait(false), null);
    }

    protected abstract TResult Failure(TRequest request, string error);
    protected abstract TChunk Terminal(TResult result, string? error);
    protected abstract bool IsDone(TChunk chunk);
    protected abstract TResult? ResultOf(TChunk chunk);
    protected abstract string? ErrorOf(TChunk chunk);
    protected virtual TResult Unterminated(TRequest request, string? lastError) => Failure(request, lastError ?? "Streaming execution completed without a terminal result.");
    protected virtual TResult StampResult(TResult result) => result;
    protected virtual TChunk StampChunk(TChunk chunk) => chunk;
    protected virtual TimeSpan? Budget(TRequest request) => null;
    protected virtual string TimeoutMessage(TRequest request) => "Job execution timed out.";

    public async Task<string> CallAsync(string payloadJson, CancellationToken ct)
        => JsonSerializer.Serialize(await AnswerAsync(Parse(payloadJson), ct).ConfigureAwait(false), ResultJson);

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
        var state = new StreamState();
        await using var chunks = RunStreamingAsync(request, job.Token).GetAsyncEnumerator(job.Token);
        while (true)
        {
            var chunk = await TryMoveNextChunkAsync(chunks, request, state, ct).ConfigureAwait(false);
            if (!state.Moved) { break; }

            var stamped = StampChunk(chunk!);
            state.Captured = ResultOf(stamped) ?? state.Captured;
            state.LastError = ErrorOf(stamped) is { } err && !string.IsNullOrWhiteSpace(err) ? err : state.LastError;
            var done = IsDone(stamped);
            yield return Frame(stamped, done);
            if (done) { yield break; }
        }

        yield return state.Failure is not null
            ? Frame(Terminal(Failure(request, state.Failure), state.Failure), done: true)
            : Frame(Terminal(state.Captured ?? Unterminated(request, state.LastError), null), done: true);
    }

    private sealed class StreamState
    {
        public bool Moved;
        public TResult? Captured;
        public string? LastError;
        public string? Failure;
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remote synapse RPC stream boundary serializes handler failure into wire frame.")]
    private async Task<TChunk?> TryMoveNextChunkAsync(IAsyncEnumerator<TChunk> chunks, TRequest request, StreamState state, CancellationToken ct)
    {
        try
        {
            state.Moved = await chunks.MoveNextAsync().ConfigureAwait(false);
            return state.Moved ? chunks.Current : default;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            logger.LogWarning("{Capability} job {JobId} timed out.", Capability, JobId(request));
            state.Moved = false;
            state.Failure = TimeoutMessage(request);
            return default;
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "{Capability} job {JobId} failed with {ErrorType}.", Capability, JobId(request), error.GetType().Name);
            state.Moved = false;
            state.Failure = error.Message;
            return default;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Remote synapse RPC unary boundary serializes handler failure into wire result.")]
    private async Task<TResult> AnswerAsync(TRequest request, CancellationToken ct)
    {
        if (Refused(request) is { } refusal) { return Failure(request, refusal); }

        using var timeout = Budget(request) is { } budget ? new CancellationTokenSource(budget, clock) : null;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout?.Token ?? CancellationToken.None);
        try { return StampResult(await RunAsync(request, job.Token).ConfigureAwait(false)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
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
        if (refusal is not null) { logger.LogInformation("Refused {Capability} job {JobId}: {Refusal}.", Capability, JobId(request), refusal); }
        return refusal;
    }

    private TRequest Parse(string payloadJson)
        => JsonSerializer.Deserialize(payloadJson, RequestJson) ?? throw new InvalidDataException($"The {Capability} call carried no request.");

    private RemoteSynapseFrame Frame(TChunk chunk, bool done) => new(JsonSerializer.Serialize(chunk, ChunkJson), done);
}
