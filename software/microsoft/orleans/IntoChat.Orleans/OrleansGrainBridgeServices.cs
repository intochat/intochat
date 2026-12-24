using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Host.Runtime;
using IntoChat.Invocation;

namespace IntoChat.Orleans;

internal sealed class OrleansGrainSignalSink(
    ISignalStream? signalStream = null,
    HostInMemoryHeldSynapses? heldSynapses = null) : IGrainSignalSink
{
    public async Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var impulse = new Impulse<Signal>(CauseId.New(), source, signal);
        if (!ephemeral && heldSynapses is not null)
        {
            heldSynapses.Record(source.Brain, impulse);
        }

        if (signalStream is not null)
        {
            await signalStream.PublishAsync(source.Brain, impulse, ct).ConfigureAwait(false);
        }
    }
}

internal sealed class OrleansGrainBrainResolver(
    OrleansBrainFactory factory,
    IServiceProvider services) : IGrainBrainResolver
{
    public IBrain ResolveBrain(BrainId brainId)
    {
        var brain = factory.CreateBrain(brainId);
        ContractGrainBridge.BindBrain(brain, services);
        return new ContractResolvingBrain(brain, services);
    }

    private sealed class ContractResolvingBrain(IBrain inner, IServiceProvider services) : IBrain
    {
        public BrainId Id => inner.Id;
        public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default) => inner.GetSynapsesAsync(ct);
        public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default) => inner.ConnectAsync(synapse, ct);
        public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default) => inner.DisconnectAsync(id, ct);
        public ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default) => inner.SendAsync(signal, ct);
        public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default) => inner.SendAsync(target, signal, ct);
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal => inner.AskAsync<TReply>(request, ct);
        public ValueTask<Impulse<TReply>> AskAsync<TReply>(NeuronId target, Signal request, CancellationToken ct = default) where TReply : Signal => inner.AskAsync<TReply>(target, request, ct);
        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default) => inner.PropagateAsync(signal, ct);
        public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default) => inner.PropagateAsync(target, signal, ct);
        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal => inner.On<TSignal>(ct);
        public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal => inner.On<TSignal>(source, ct);
        public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default) => inner.LearnAsync(cause, outcome, ct);
        public T Get<T>(NeuronId id) where T : class
            => ContractGrainBridge.TryResolve(services, typeof(T), id, out var bridged) && bridged is T typed
                ? typed
                : inner.Get<T>(id);
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
