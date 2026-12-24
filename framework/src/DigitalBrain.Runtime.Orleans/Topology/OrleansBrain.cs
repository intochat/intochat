using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Streams;

namespace DigitalBrain.Runtime.Orleans.Topology;

public sealed class OrleansBrain(BrainId id, IGrainFactory grainFactory, IClusterClient? clusterClient = null, IServiceProvider? services = null) : IBrain
{
    private IStreamProvider? ResolveStreamProvider()
        => clusterClient?.GetStreamProvider(BrainStorage.StreamProvider)
            ?? services?.GetKeyedService<IStreamProvider>(BrainStorage.StreamProvider);
    public BrainId Id { get; } = id.IsEmpty
        ? throw new ArgumentException("Brain requires a valid BrainId.", nameof(id))
        : id;

    private IBrainGraph Graph => grainFactory.GetGrain<IBrainGraph>(Id.Value);

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => await Graph.GetSynapsesAsync(ct);

    public async ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        var edge = synapse as SynapseEdge ?? new SynapseEdge(synapse.Id, synapse.Source, synapse.Target);
        await Graph.ConnectAsync(edge, ct);
        if (edge.Source.Type is { Length: > 0 } sType && edge.Source.Key is { Length: > 0 } sKey)
        {
            var sourceId = new NeuronId(Id, sType, sKey);
            await grainFactory.GetGrain<INeuron>(GrainId.Create(sType, sourceId.ToString())).Connect(edge, ct);
        }
    }

    public async ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        _ = await Graph.DisconnectAsync(id, ct);
    }

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseId.New();
        var signalType = signal.GetType();
        var matched = await Graph.MatchAndRecordAsync(cause, signalType.Name, signalType.FullName, ct);
        if (matched.Length > 0)
        {
            var tasks = new List<Task>(matched.Length);
            for (var i = 0; i < matched.Length; i++)
            {
                var edge = matched[i];
                if (edge.Target.Type is { Length: > 0 } tType && edge.Target.Key is { Length: > 0 } tKey)
                {
                    var targetId = new NeuronId(Id, tType, tKey);
                    tasks.Add(grainFactory.GetGrain<INeuron>(GrainId.Create(tType, targetId.ToString()))
                        .Fire(new Impulse<Signal>(cause, null, signal, edge.EffectiveWeight)));
                }
            }

            if (tasks.Count == 1)
            {
                await tasks[0];
            }
            else if (tasks.Count > 1)
            {
                await Task.WhenAll(tasks);
            }
        }

        if (ResolveStreamProvider() is { } provider)
        {
            var streamId = StreamId.Create(Id.Value, signalType.FullName ?? signalType.Name);
            await provider.GetStream<Impulse<Signal>>(streamId).OnNextAsync(new Impulse<Signal>(cause, null, signal));
        }

        return cause;
    }

    public async ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseId.New();
        await grainFactory.GetGrain<INeuron>(GrainId.Create(target.Type, target.ToString())).Fire(new Impulse<Signal>(cause, null, signal));
        return cause;
    }

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        await foreach (var impulse in PropagateAsync(request, ct))
        {
            if (impulse.Signal is TReply typed)
            {
                return new Impulse<TReply>(impulse.Cause, impulse.Source, typed, impulse.Weight);
            }
        }

        throw new InvalidOperationException($"No reply of type '{typeof(TReply).Name}' was produced.");
    }

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(
        NeuronId target,
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        await foreach (var impulse in PropagateAsync(target, request, ct))
        {
            if (impulse.Signal is TReply typed)
            {
                return new Impulse<TReply>(impulse.Cause, impulse.Source, typed, impulse.Weight);
            }
        }

        throw new InvalidOperationException($"No reply of type '{typeof(TReply).Name}' was produced by '{target}'.");
    }

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var cause = await SendAsync(signal, ct);
        yield return new Impulse<Signal>(cause, null, signal);
    }

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        NeuronId target,
        Signal signal,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        var cause = CauseId.New();
        return grainFactory.GetGrain<INeuron>(GrainId.Create(target.Type, target.ToString())).Propagate(new Impulse<Signal>(cause, null, signal), ct);
    }

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => On<TSignal>(NeuronTarget.All, ct);

    public async IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var streamProvider = ResolveStreamProvider();
        if (streamProvider is null) { yield break; }

        var channel = Channel.CreateUnbounded<Impulse<TSignal>>();
        var key = typeof(TSignal) == typeof(Signal) ? "*" : (typeof(TSignal).FullName ?? typeof(TSignal).Name);
        var stream = streamProvider.GetStream<Impulse<Signal>>(StreamId.Create(Id.Value, key));

        var handle = await stream.SubscribeAsync((impulse, _) =>
        {
            if (impulse.Signal is TSignal typed
                && (impulse.Source is not { } src || source.Matches(src)))
            {
                channel.Writer.TryWrite(new Impulse<TSignal>(impulse.Cause, impulse.Source, typed, impulse.Weight));
            }

            return Task.CompletedTask;
        });

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(ct))
            {
                yield return item;
            }
        }
        finally
        {
            await handle.UnsubscribeAsync();
        }
    }

    public async ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        _ = await Graph.ReinforceAsync(cause, outcome, ct);
    }

    public T Get<T>(NeuronId id) where T : class
    {
        if (typeof(IGrainWithStringKey).IsAssignableFrom(typeof(T)))
        {
            return (T)(object)grainFactory.GetGrain(typeof(T), id.ToString());
        }

        throw new InvalidOperationException($"Type '{typeof(T).FullName}' does not implement INeuron / IGrainWithStringKey.");
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
