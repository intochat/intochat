using System.Runtime.CompilerServices;
using IntoChat.Contracts;
using IntoChat.Neurons;

namespace IntoChat.Host.Client;

internal sealed class LazyInitializedBrain(
    BrainId id,
    Func<ValueTask<IBrain>> openAsync,
    INeuronProxies proxies) : IBrain, IBrainContractBridge
{
    private IBrain? _resolved;

    public BrainId Id => id;

    public T Get<T>() where T : class => proxies.Get<T>(id);

    public T Get<T>(string key) where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return key.Contains('/')
            ? proxies.Get<T>(PlainNeuronContracts.IdOf(typeof(T), key))
            : proxies.Get<T>(id, key);
    }

    public T Get<T>(NeuronId target) where T : class => proxies.Get<T>(target);

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
        => await (await ResolveAsync()).MountAsync(neuron, ct);

    public async ValueTask UnmountAsync(NeuronId target, CancellationToken ct = default)
        => await (await ResolveAsync()).UnmountAsync(target, ct);

    public async ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => await (await ResolveAsync()).ConnectAsync(synapse, ct);

    public async ValueTask DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
        => await (await ResolveAsync()).DisconnectAsync(synapseId, ct);

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => await (await ResolveAsync()).GetSynapsesAsync(ct);

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
        => await (await ResolveAsync()).SendAsync(signal, ct);

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
        => await (await ResolveAsync()).AskAsync<TReply>(request, ct);

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var brain = await ResolveAsync();
        await foreach (var item in brain.PropagateAsync(signal, ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync();
        await foreach (var item in brain.On<TSignal>(ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync();
        await foreach (var item in brain.On<TSignal>(source, ct))
        {
            yield return item;
        }
    }

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        INeuron source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var brain = await ResolveAsync();
        await foreach (var item in brain.On<TSignal>(source, ct))
        {
            yield return item;
        }
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => await (await ResolveAsync()).LearnAsync(cause, outcome, ct);

    public ValueTask DisposeAsync()
        => _resolved is not null ? _resolved.DisposeAsync() : ValueTask.CompletedTask;

    private async ValueTask<IBrain> ResolveAsync()
        => _resolved ??= await openAsync();
}
