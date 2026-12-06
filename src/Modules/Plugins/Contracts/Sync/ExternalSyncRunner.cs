using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.Plugins.Contracts.Sync;

/// <summary>
/// Represents a connector's incremental sync state with its last high-water cursor.
/// </summary>
public sealed record ExternalSyncSnapshot<TState>(TState State, DateTimeOffset? Cursor)
{
    public ExternalSyncSnapshot() : this(default!, null) { }
}

/// <summary>
/// Fetches incremental deltas from an external service (e.g. GitHub, Linear, Salesforce) since a cursor.
/// </summary>
public interface IExternalDeltaSource<TDelta>
{
    ValueTask<IReadOnlyList<TDelta>> FetchDeltasSinceAsync(DateTimeOffset? since, CancellationToken cancellationToken = default);
}

/// <summary>
/// Reusable incremental sync coordinator for external service neurons.
/// Owns cursor advancement and fold semantics so service neurons only supply delta fetching and state projection.
/// </summary>
public static class ExternalSyncRunner
{
    public static async ValueTask<ExternalSyncSnapshot<TState>> SyncOnceAsync<TState, TDelta>(
        ExternalSyncSnapshot<TState> current,
        IExternalDeltaSource<TDelta> source,
        Func<TState, TDelta, TState> apply,
        Func<TDelta, DateTimeOffset> timestampOf,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(apply);
        ArgumentNullException.ThrowIfNull(timestampOf);

        var deltas = await source.FetchDeltasSinceAsync(current.Cursor, cancellationToken).ConfigureAwait(false);
        if (deltas.Count == 0)
        {
            return current;
        }

        var nextState = current.State;
        var nextCursor = current.Cursor;
        foreach (var delta in deltas)
        {
            nextState = apply(nextState, delta);
            var ts = timestampOf(delta);
            if (nextCursor is null || ts > nextCursor.Value)
            {
                nextCursor = ts;
            }
        }

        return new ExternalSyncSnapshot<TState>(nextState, nextCursor);
    }
}

/// <summary>
/// Reusable base neuron for external service integrations (GitHub, Linear, Salesforce, etc.).
/// Owns incremental cursor persistence and delta folding via <see cref="ExternalSyncRunner"/>;
/// subclasses only supply <see cref="FetchDeltasSinceAsync"/>, <see cref="ApplyDelta"/>, and <see cref="TimestampOf"/>.
/// </summary>
public abstract class ExternalSyncNeuron<TState, TDelta> : Neuron<ExternalSyncSnapshot<TState>>
{
    protected abstract ValueTask<IReadOnlyList<TDelta>> FetchDeltasSinceAsync(
        DateTimeOffset? since,
        CancellationToken cancellationToken);

    protected abstract TState ApplyDelta(TState state, TDelta delta);

    protected abstract DateTimeOffset TimestampOf(TDelta delta);

    protected async Task<ExternalSyncSnapshot<TState>> SyncOnceAsync(CancellationToken cancellationToken = default)
    {
        var source = new DelegateDeltaSource(FetchDeltasSinceAsync);
        var next = await ExternalSyncRunner.SyncOnceAsync(
            State,
            source,
            ApplyDelta,
            TimestampOf,
            cancellationToken);

        if (!ReferenceEquals(next, State))
        {
            await Store(next);
        }

        return next;
    }

    private sealed class DelegateDeltaSource(
        Func<DateTimeOffset?, CancellationToken, ValueTask<IReadOnlyList<TDelta>>> fetch)
        : IExternalDeltaSource<TDelta>
    {
        public ValueTask<IReadOnlyList<TDelta>> FetchDeltasSinceAsync(
            DateTimeOffset? since,
            CancellationToken cancellationToken = default) => fetch(since, cancellationToken);
    }
}
