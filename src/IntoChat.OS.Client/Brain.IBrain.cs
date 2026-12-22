using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Invocation;

namespace IntoChat.OS.Client;

public sealed partial class Brain
{
    ValueTask<IReadOnlyList<ISynapse>> IBrain.GetSynapsesAsync(CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot inspect brain synapses directly.");

    ValueTask IBrain.MountAsync(INeuron neuron, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot mount neurons directly.");

    ValueTask IBrain.UnmountAsync(NeuronId id, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot unmount neurons directly.");

    ValueTask IBrain.ConnectAsync(ISynapse synapse, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot connect synapses directly.");

    ValueTask IBrain.DisconnectAsync(SynapseId id, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot disconnect synapses directly.");

    ValueTask<CauseId> IBrain.SendAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("External CLI scripts invoke neuron contracts via Get<T>(); direct signal publishing requires an in-brain neuron host.");
    }

    ValueTask<Impulse<TReply>> IBrain.AskAsync<TReply>(Signal request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("External CLI scripts invoke neuron contracts via Get<T>(); direct AskAsync requires an in-brain neuron host.");
    }

    IAsyncEnumerable<Impulse<Signal>> IBrain.PropagateAsync(Signal signal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("External CLI scripts invoke neuron contracts via Get<T>(); direct PropagateAsync requires an in-brain neuron host.");
    }

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(CancellationToken ct)
        => FollowImpulsesAsync<TSignal>(NeuronTarget.All, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(NeuronTarget source, CancellationToken ct)
        => FollowImpulsesAsync<TSignal>(source, ct);

    IAsyncEnumerable<Impulse<TSignal>> IBrain.On<TSignal>(INeuron source, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        return FollowImpulsesAsync<TSignal>(source.Id, ct);
    }

    ValueTask IBrain.LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct)
        => throw new NotSupportedException("External CLI scripts cannot invoke LearnAsync directly.");

    ValueTask IAsyncDisposable.DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    private async IAsyncEnumerable<Impulse<TSignal>> FollowImpulsesAsync<TSignal>(
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        var serverPublisher = ResolveTargetPublisher(source);
        await foreach (var (envelope, signal) in StreamDecoded([typeof(TSignal)], serverPublisher, ct).WithCancellation(ct))
        {
            var publisher = ParsePublisher(envelope.Publisher);
            if (!source.Matches(publisher)) { continue; }
            var cause = new CauseId((UInt128)Math.Max(1L, envelope.Sequence));
            yield return new Impulse<TSignal>(cause, publisher, (TSignal)signal);
        }
    }

    private string? ResolveTargetPublisher(NeuronTarget target)
        => target.Type is not null && target.Key is not null
            ? new NeuronId(Id, target.Type, target.Key).ToString()
            : null;

    private (string? ServerPublisher, NeuronTarget? TargetFilter, string? StringFilter) ResolveSourceFilter(object? from)
    {
        switch (from)
        {
            case null:
                return (null, null, null);
            case NeuronId id:
                return (id.ToString(), null, null);
            case NeuronTarget target:
                return (ResolveTargetPublisher(target), target, null);
            case INeuron neuron:
                return (neuron.Id.ToString(), null, null);
            case NeuronProxy proxy:
                return (proxy.Target.ToString(), null, null);
            case string text:
                var server = NeuronsEdge.ResolvePublisherFilter(text, out var clientFilter);
                return (server, null, clientFilter);
            default:
                throw new ArgumentException($"Unsupported signal source '{from.GetType().Name}'.", nameof(from));
        }
    }
}
