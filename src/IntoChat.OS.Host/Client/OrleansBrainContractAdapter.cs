using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Host.Client;

public sealed class OrleansBrainContractAdapter(IBrain inner, INeuronProxies proxies) : IBrain, IBrainContractBridge
{
    public BrainId Id => inner.Id;

    public T Get<T>() where T : class => proxies.Get<T>(Id);

    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return key.Contains('/')
            ? proxies.Get<T>(PlainNeuronContracts.IdOf(typeof(T), key))
            : proxies.Get<T>(Id, key);
    }

    public T Get<T>(NeuronId id) where T : class => proxies.Get<T>(id);

    public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default) => inner.MountAsync(neuron, ct);

    public ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default) => inner.UnmountAsync(id, ct);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => inner.ConnectAsync(synapse, ct);

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) => inner.DisconnectAsync(id, ct);

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) => inner.GetSynapsesAsync(ct);

    public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => inner.SendAsync(signal, ct);

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
        => inner.AskAsync<TReply>(request, ct);

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default)
        => inner.PropagateAsync(signal, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => inner.On<TSignal>(ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal
        => inner.On<TSignal>(source, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron source, CancellationToken ct = default) where TSignal : Signal
        => inner.On<TSignal>(source, ct);

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => inner.LearnAsync(cause, outcome, ct);

    public ValueTask DisposeAsync() => inner.DisposeAsync();
}
