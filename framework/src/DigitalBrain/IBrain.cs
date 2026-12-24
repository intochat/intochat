namespace DigitalBrain;

public interface IBrain : IAsyncDisposable
{
    BrainId Id { get; }

    ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default);

    ValueTask MountAsync(INeuron neuron, CancellationToken ct = default);

    ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default);

    ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default);

    ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default);

    ValueTask<CauseId> SendAsync(
        Signal signal,
        CancellationToken ct = default);

    ValueTask<Impulse<TReply>> AskAsync<TReply>(
        Signal request,
        CancellationToken ct = default) where TReply : Signal;

    IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        CancellationToken ct = default);

    IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        CancellationToken ct = default) where TSignal : Signal;

    IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        INeuron source,
        CancellationToken ct = default) where TSignal : Signal;

    ValueTask LearnAsync(
        CauseId cause,
        Outcome outcome,
        CancellationToken ct = default);

    T Get<T>(NeuronId id) where T : class => NeuronProxies.Create<T>(this, id);

    T Get<T>(string key = "") where T : class => NeuronProxies.Create<T>(this, new NeuronId(Id, typeof(T).Name, key));
}
