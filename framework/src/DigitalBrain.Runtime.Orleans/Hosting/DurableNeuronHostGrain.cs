using DigitalBrain.Invocation;
using DigitalBrain.Kernel;
using DigitalBrain.Runtime.Orleans.Placement;
using Orleans;
using Orleans.Journaling;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>
/// The host of a <see cref="DigitalBrain.Neurons.DurableNeuronAttribute"/> class: persists neuron state via official
/// <c>Orleans.Journaling</c> (<see cref="IDurableStateManager"/>) append-only WAL while keeping full DigitalBrain
/// caller admission, brain-affine placement, and signal outbox publishing.
/// </summary>
[GrainType(NeuronTypeRegistry.DurableGrainType), BrainAffinePlacement]
internal sealed class DurableNeuronHostGrain : NeuronHostGrainBase
{
    private readonly IDurableStateManager _stateManager;
    private readonly IDurableValue<byte[]?> _stateBytes;

    public DurableNeuronHostGrain(
        IDurableStateManager stateManager,
        NeuronTypeRegistry types,
        IGrainFactory grains)
        : base(types, grains)
    {
        _stateManager = stateManager ?? throw new ArgumentNullException(nameof(stateManager));
        _stateBytes = _stateManager.GetOrAddValue<byte[]?>("state");
    }

    protected override string GrainTypeName => NeuronTypeRegistry.DurableGrainType;

    internal override INeuronStore CreateNeuronStore(
        NeuronId id,
        NeuronRegistration registration,
        IBrainJournal journal,
        ISignalNudge nudge,
        Func<Stamp> stamp)
        => new DurableJournalNeuronStore(id, _stateManager, _stateBytes, journal, nudge, stamp);
}

internal sealed class DurableJournalNeuronStore(
    NeuronId id,
    IDurableStateManager stateManager,
    IDurableValue<byte[]?> stateBytes,
    IBrainJournal journal,
    ISignalNudge nudge,
    Func<Stamp> stamp) : INeuronStore
{
    public Task<TState?> Load<TState>() where TState : class
    {
        var raw = stateBytes.Value;
        var decoded = raw is { Length: > 0 }
            ? (TState?)RuntimeProtocol.Deserialize(raw, typeof(TState))
            : null;
        return Task.FromResult(decoded);
    }

    public async Task Save<TState>(TState next, IReadOnlyList<Signal> signals) where TState : class
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(signals);

        stateBytes.Value = RuntimeProtocol.SerializeToUtf8Bytes(next, next.GetType());
        await stateManager.WriteStateAsync(CancellationToken.None).ConfigureAwait(true);

        await CommitSignalsAndCursorAsync(signals).ConfigureAwait(true);
    }

    public Task Publish(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return signal.GetType().IsDefined(typeof(EphemeralSignalAttribute), inherit: false)
            ? PublishEphemeral(signal)
            : CommitSignalsAndCursorAsync([signal]);
    }

    public Task PublishEphemeral(Signal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return nudge.Offered(id, signal, CancellationToken.None);
    }

    public async Task Clear()
    {
        stateBytes.Value = null;
        await stateManager.WriteStateAsync(CancellationToken.None).ConfigureAwait(true);
        await CommitSignalsAndCursorAsync([]).ConfigureAwait(true);
    }

    private async Task CommitSignalsAndCursorAsync(IReadOnlyList<Signal> signals)
    {
        var reaction = ReactionScope.Of(id);
        var cursor = reaction?.Move();
        if (signals.Count == 0 && cursor is null)
        {
            return;
        }

        var commit = new Commit(id, State: null, signals, cursor, stamp());
        var result = await journal.Append(commit, CancellationToken.None).ConfigureAwait(true);
        reaction?.Carry(result.Version);

        if (signals.Count > 0)
        {
            var lastPos = new Position(result.FirstPosition.Value + signals.Count - 1);
            await nudge.Appended(id, result.Journaled(commit), lastPos, CancellationToken.None).ConfigureAwait(true);
        }
    }
}
