using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using DigitalBrain.Serialization;

namespace DigitalBrain;

public interface INeuron
{
    NeuronId Id { get; }

    ActivationThreshold Threshold => ActivationThreshold.Default;

    ValueTask OnActivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    ValueTask OnDeactivatedAsync(CancellationToken ct = default) => ValueTask.CompletedTask;

    IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default);
}

public abstract class NeuronBase(NeuronId id, ActivationThreshold? threshold = null) : INeuron
{
    public NeuronId Id { get; } = id;

    public ActivationThreshold Threshold { get; } = threshold ?? ActivationThreshold.Default;

    public abstract IAsyncEnumerable<Signal> ReactAsync(SignalEnvelope stimulus, CancellationToken ct = default);
}

[JsonConverter(typeof(ParsableStringJsonConverter<ConcurrencyToken>))]
public readonly record struct ConcurrencyToken : IParsable<ConcurrencyToken>
{
    public static ConcurrencyToken Initial { get; } = new("v0");

    public ConcurrencyToken(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        Value = value;
    }

    public string Value { get; }

    public static ConcurrencyToken NextUnique() => new($"etag:{Guid.NewGuid():N}");

    public static ConcurrencyToken Parse(string s, IFormatProvider? provider = null)
        => TryParse(s, provider, out var token) ? token : throw new FormatException("Invalid ConcurrencyToken.");

    public static bool TryParse([NotNullWhen(true)] string? s, IFormatProvider? provider, out ConcurrencyToken result)
    {
        result = default;
        if (string.IsNullOrWhiteSpace(s)) { return false; }
        result = new ConcurrencyToken(s);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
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

public interface INeuronState<TState>
    where TState : class
{
    TState Current { get; }

    ConcurrencyToken Version { get; }

    ValueTask InitializeAsync(Func<TState> initialFactory, CancellationToken ct = default);

    ValueTask UpdateAsync(Func<TState, TState> transition, CancellationToken ct = default);
}

public sealed class PersistentNeuronState<TState>(NeuronId neuronId, INeuronStateStore store)
    : INeuronState<TState>, IDisposable
    where TState : class
{
    private readonly INeuronStateStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly SemaphoreSlim _turnLock = new(1, 1);
    private TState? _current;
    private ConcurrencyToken _version = ConcurrencyToken.Initial;

    public TState Current => _current ?? throw new InvalidOperationException($"State for neuron '{neuronId}' is not initialized.");

    public ConcurrencyToken Version => _version;

    public async ValueTask InitializeAsync(Func<TState> initialFactory, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(initialFactory);
        await _turnLock.WaitAsync(ct);
        try
        {
            var (loaded, token) = await _store.LoadStateAsync<TState>(neuronId, ct);
            _current = loaded ?? initialFactory();
            _version = token ?? ConcurrencyToken.Initial;
        }
        finally
        {
            _ = _turnLock.Release();
        }
    }

    public async ValueTask UpdateAsync(Func<TState, TState> transition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(transition);
        await _turnLock.WaitAsync(ct);
        try
        {
            var current = _current ?? throw new InvalidOperationException($"State for neuron '{neuronId}' is not initialized.");
            var nextState = transition(current);
            var nextToken = ConcurrencyToken.NextUnique();
            await _store.SaveStateAsync(neuronId, nextState, _version, nextToken, ct);
            _current = nextState;
            _version = nextToken;
        }
        finally
        {
            _ = _turnLock.Release();
        }
    }

    public void Dispose() => _turnLock.Dispose();
}
