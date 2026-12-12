using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Storage;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// Native Orleans 10.4 per-activation neuron store: holds the grain's own <see cref="RecordStamp"/> (including the true
/// Azure Blob HTTP ETag) directly on the activation instance, persists state and reaction cursors independently through
/// <see cref="SealingBrainRecordStore"/>, and touches the brain's signal outbox only when durable signals are emitted.
/// </summary>
internal sealed class OrleansNeuronStore(
    NeuronId id,
    string stateName,
    bool stateless,
    OrleansBrainJournal journal,
    ISignalNudge nudge,
    Func<Stamp> stamp,
    Action deactivateOnConflict) : INeuronStore
{
    private readonly string _ownerKey = OrleansBrainJournal.GrainOwnerKey(id);
    private RecordStamp? _stateStamp;

    public async Task<TState?> Load<TState>() where TState : class
    {
        if (stateless)
        {
            return null;
        }

        var loaded = await journal.Records.ReadAsync(_ownerKey, stateName, CancellationToken.None).ConfigureAwait(true);
        _stateStamp = loaded.Stamp;
        return loaded.Exists ? (TState?)RuntimeProtocol.Deserialize(loaded.Bytes, typeof(TState)) : null;
    }

    public Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
    {
        ArgumentNullException.ThrowIfNull(signals);
        RefuseStateless();
        var type = next?.GetType() ?? typeof(TState);
        var bytes = RuntimeProtocol.SerializeToUtf8Bytes(next, type);
        return CommitAsync(StateChange.Write, bytes, signals);
    }

    public Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return signal.GetType().IsDefined(typeof(EphemeralSignalAttribute), inherit: false)
            ? PublishEphemeral(signal)
            : CommitAsync(StateChange: null, ReadOnlyMemory<byte>.Empty, [signal]);
    }

    public Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return nudge.Offered(id, signal, CancellationToken.None);
    }

    public Task Clear()
    {
        RefuseStateless();
        return CommitAsync(Kernel.StateChange.Clear, ReadOnlyMemory<byte>.Empty, []);
    }

    private async Task CommitAsync(StateChange? StateChange, ReadOnlyMemory<byte> stateBytes, IReadOnlyList<Signal> signals)
    {
        var reaction = ReactionScope.Of(id);
        var cursor = reaction?.Move();

        try
        {
            if (StateChange is { } change)
            {
                _stateStamp = await journal.Records.WriteWithStampAsync(
                    _ownerKey,
                    stateName,
                    change,
                    stateBytes,
                    stateType: null,
                    _stateStamp,
                    CancellationToken.None).ConfigureAwait(true);
            }

            if (cursor is not null)
            {
                var cursorWrite = cursor.ToRecord();
                var cursorStamp = await journal.Records.WriteExpectedVersionAsync(_ownerKey, cursorWrite, CancellationToken.None).ConfigureAwait(true);
                reaction!.Carry(cursorStamp.Version);
            }

            if (signals.Count == 0)
            {
                await journal.FlushOutboxMetadataIfDirtyAsync(CancellationToken.None).ConfigureAwait(true);
                return;
            }

            var traceStamp = stamp();
            var outcome = await journal.AppendSignalsOnlyAsync(id, signals, traceStamp, CancellationToken.None).ConfigureAwait(true);
            var lastPos = new Position(outcome.FirstPosition.Value + signals.Count - 1);
            await nudge.Appended(id, outcome.Journaled, lastPos, CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception conflict) when (conflict is StaleVersionException or InconsistentStateException)
        {
            _stateStamp = null;
            deactivateOnConflict();
            throw;
        }
    }

    private void RefuseStateless()
    {
        if (stateless)
        {
            throw new InvalidOperationException($"{id.Type} is a [StatelessNeuron] class: it has no state to save; publish with Publish instead.");
        }
    }
}
