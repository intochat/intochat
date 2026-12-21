namespace DigitalBrain;

public interface INeuronContext
{
    BrainId BrainId { get; }

    NeuronId Self { get; }

    TimeProvider Time { get; }

    TContract Get<TContract>() where TContract : class;

    TContract Get<TContract>(NeuronKey key) where TContract : class;

    TContract Get<TContract>(NeuronId id) where TContract : class;
}

public interface INeuronStateStore
{
    ValueTask<(TState? State, ConcurrencyToken? Token)> LoadStateAsync<TState>(
        NeuronId neuronId,
        CancellationToken ct = default);

    ValueTask SaveStateAsync<TState>(
        NeuronId neuronId,
        TState state,
        ConcurrencyToken expectedToken,
        ConcurrencyToken nextToken,
        CancellationToken ct = default);
}

public interface INeuron
{
    NeuronId Id { get; }

    ActivationThreshold Threshold => ActivationThreshold.Default;

    ValueTask OnActivatedAsync(INeuronContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronContext context,
        CancellationToken ct = default);
}

public abstract class NeuronBase(NeuronId id, ActivationThreshold? threshold = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public ActivationThreshold Threshold { get; } = threshold ?? ActivationThreshold.Default;

    public virtual ValueTask OnActivatedAsync(INeuronContext context, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public virtual ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public abstract IAsyncEnumerable<Signal> ReactAsync(
        SignalEnvelope stimulus,
        INeuronContext context,
        CancellationToken ct = default);
}

public abstract class StatefulNeuron<TState>(
    NeuronId id,
    INeuronStateStore stateStore,
    ActivationThreshold? threshold = null)
    : NeuronBase(id, threshold)
    where TState : class
{
    private readonly INeuronStateStore _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
    private TState? _state;
    private ConcurrencyToken _version = ConcurrencyToken.Initial;

    protected TState State => _state ?? throw new InvalidOperationException($"StatefulNeuron '{Id}' has not been activated.");

    protected ConcurrencyToken Version => _version;

    protected abstract TState CreateInitialState();

    public override async ValueTask OnActivatedAsync(INeuronContext context, CancellationToken ct = default)
    {
        var (loaded, token) = await _stateStore.LoadStateAsync<TState>(Id, ct);
        _state = loaded ?? CreateInitialState();
        _version = token ?? ConcurrencyToken.Initial;
    }

    protected async ValueTask CommitStateAsync(TState nextState, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(nextState);
        var nextVersion = ConcurrencyToken.NextUnique();
        await _stateStore.SaveStateAsync(Id, nextState, _version, nextVersion, ct);
        _state = nextState;
        _version = nextVersion;
    }
}
