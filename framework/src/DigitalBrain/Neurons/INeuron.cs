using DigitalBrain.Information;
using DigitalBrain.Streams;
using DigitalBrain.Vectors;

namespace DigitalBrain;

public interface INeuronTurnContext
{
    BrainId BrainId { get; }

    NeuronId Self { get; }

    IContentAddressedStore ContentStore { get; }

    IBrainPersistenceStore? PersistenceStore { get; }

    TimeProvider Time { get; }

    ValueTask EmitAsync(
        Signal signal,
        ContentSlice? attachedContent = null,
        SemanticVector? meaningVector = null,
        OutcomeValence valence = default,
        CancellationToken ct = default);

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(NeuronKey key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;
}

public interface INeuron
{
    NeuronId Id { get; }

    IReadOnlyList<CapabilityId> Capabilities { get; }

    SemanticVector? MeaningAnchor => null;

    ActivationThreshold Threshold => ActivationThreshold.Default;

    ValueTask OnActivatedAsync(INeuronTurnContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronTurnContext context,
        CancellationToken ct = default);
}

public abstract class NeuronBase(
    NeuronId id,
    IReadOnlyList<CapabilityId>? capabilities = null,
    ActivationThreshold? threshold = null,
    SemanticVector? meaningAnchor = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public IReadOnlyList<CapabilityId> Capabilities { get; } = capabilities ?? [];

    public ActivationThreshold Threshold { get; } = threshold ?? ActivationThreshold.Default;

    public SemanticVector? MeaningAnchor { get; } = meaningAnchor;

    public virtual ValueTask OnActivatedAsync(INeuronTurnContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public virtual ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public abstract IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronTurnContext context,
        CancellationToken ct = default);
}

public abstract class StatefulNeuron<TState>(
    NeuronId id,
    IReadOnlyList<CapabilityId>? capabilities = null,
    ActivationThreshold? threshold = null,
    SemanticVector? meaningAnchor = null)
    : NeuronBase(id, capabilities, threshold, meaningAnchor)
    where TState : class
{
    private TState? _currentState;
    private ConcurrencyToken _concurrencyToken = ConcurrencyToken.Initial;

    protected TState State => _currentState ?? throw new InvalidOperationException($"StatefulNeuron '{Id}' has not been activated yet.");

    protected ConcurrencyToken Version => _concurrencyToken;

    protected abstract TState CreateInitialState();

    public override async ValueTask OnActivatedAsync(INeuronTurnContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.PersistenceStore is not null)
        {
            var (loaded, token) = await context.PersistenceStore.LoadNeuronStateAsync<TState>(Id, ct);
            if (loaded is not null)
            {
                _currentState = loaded;
                _concurrencyToken = token ?? ConcurrencyToken.Initial;
                return;
            }
        }

        _currentState = CreateInitialState();
        _concurrencyToken = ConcurrencyToken.Initial;
    }

    protected async ValueTask CommitStateAsync(
        INeuronTurnContext context,
        TState nextState,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(nextState);
        var nextVersion = ConcurrencyToken.NextUnique();
        if (context.PersistenceStore is not null)
        {
            await context.PersistenceStore.SaveNeuronStateAsync(Id, nextState, nextVersion, ct);
        }

        _currentState = nextState;
        _concurrencyToken = nextVersion;
    }
}
