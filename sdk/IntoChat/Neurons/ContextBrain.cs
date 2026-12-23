using System.Runtime.CompilerServices;
using IntoChat.Kernel;

namespace IntoChat.Neurons;

internal static class BrainSignalStream
{
    public static IAsyncEnumerable<BrainEvent<TSignal>> On<TSignal>(
        ISignalHistory history,
        string? from,
        CancellationToken ct)
        where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(history);
        var head = history.Read(long.MaxValue, 1, ct);
        return StreamTyped<TSignal>(history, head, from, ct);
    }

    public static IAsyncEnumerable<BrainEvent<Signal>> On(
        ISignalHistory history,
        Type[] signalTypes,
        string? from,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(signalTypes);
        for (var i = 0; i < signalTypes.Length; i++)
        {
            var type = signalTypes[i] ?? throw new ArgumentException("Signal type array must not contain null.", nameof(signalTypes));
            if (!typeof(Signal).IsAssignableFrom(type))
            {
                throw new ArgumentException($"{type.Name} does not inherit from Signal.", nameof(signalTypes));
            }
        }

        if (signalTypes.Length == 0)
        {
            return Empty();
        }

        var accepted = signalTypes.ToArray();
        var head = history.Read(long.MaxValue, 1, ct);
        return StreamMulti(history, head, accepted, from, ct);
    }

    public static bool MatchesPublisher(NeuronId publisher, string? from)
        => string.IsNullOrWhiteSpace(from)
            || string.Equals(publisher.ToString(), from, StringComparison.Ordinal)
            || string.Equals(publisher.Key, from, StringComparison.Ordinal)
            || string.Equals(publisher.Type, from, StringComparison.Ordinal)
            || (NeuronId.TryParse(from, out var id) && publisher == id);

    private static async IAsyncEnumerable<BrainEvent<TSignal>> StreamTyped<TSignal>(
        ISignalHistory history,
        Task<SignalPage> head,
        string? from,
        [EnumeratorCancellation] CancellationToken ct)
        where TSignal : Signal
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var since = (await head.ConfigureAwait(false)).Last;
        await foreach (var entry in history.Watch(since, linked.Token).ConfigureAwait(false))
        {
            if (entry.Signal is TSignal typed && MatchesPublisher(entry.Publisher, from))
            {
                yield return new BrainEvent<TSignal>(
                    entry.Sequence,
                    entry.Publisher,
                    entry.TraceId ?? string.Empty,
                    entry.At,
                    typed);
            }
        }
    }

    private static async IAsyncEnumerable<BrainEvent<Signal>> StreamMulti(
        ISignalHistory history, Task<SignalPage> head, Type[] accepted, string? from, [EnumeratorCancellation] CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var since = (await head.ConfigureAwait(false)).Last;
        await foreach (var entry in history.Watch(since, linked.Token).ConfigureAwait(false))
        {
            if (!MatchesPublisher(entry.Publisher, from)) { continue; }
            var signalType = entry.Signal.GetType();
            if (Array.Exists(accepted, type => type.IsAssignableFrom(signalType)))
            {
                yield return new BrainEvent<Signal>(entry.Sequence, entry.Publisher, entry.TraceId ?? string.Empty, entry.At, entry.Signal);
            }
        }
    }

    private static async IAsyncEnumerable<BrainEvent<Signal>> Empty()
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }
}

internal sealed class ContextBrain(INeuronContext context) : IBrain, IBrainContractBridge
{
    public BrainId Id => context.Id.Brain;

    public T Get<T>() where T : class => Get<T>(BrainAddress.IdOf(Id, typeof(T)));

    public T Get<T>(string key) where T : class => Get<T>(BrainAddress.IdOf(Id, typeof(T), key));

    public T Get<T>(NeuronId id) where T : class => context.Get<T>(id);

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => ValueTask.FromResult<IReadOnlyList<ISynapse>>([]);

    public ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
        => throw new NotSupportedException("ContextBrain does not support dynamic neuron mounting.");

    public ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
        => throw new NotSupportedException("ContextBrain does not support dynamic neuron unmounting.");

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => throw new NotSupportedException("ContextBrain does not support dynamic synapse connection.");

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
        => throw new NotSupportedException("ContextBrain does not support dynamic synapse disconnection.");

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        await context.Publish(signal);
        return CauseId.New();
    }

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default) where TReply : Signal
        => throw new NotSupportedException("ContextBrain does not support AskAsync.");

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(Signal signal, CancellationToken ct = default)
        => throw new NotSupportedException("ContextBrain does not support PropagateAsync.");

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => StreamImpulses<TSignal>(null, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default) where TSignal : Signal
        => StreamImpulses<TSignal>(source.ToString(), ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(INeuron source, CancellationToken ct = default) where TSignal : Signal
        => StreamImpulses<TSignal>(source.Id.ToString(), ct);

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async IAsyncEnumerable<Impulse<TSignal>> StreamImpulses<TSignal>(
        string? from,
        [EnumeratorCancellation] CancellationToken ct) where TSignal : Signal
    {
        await foreach (var evt in BrainSignalStream.On<TSignal>(RequireHistory(), from, ct))
        {
            yield return new Impulse<TSignal>(CauseId.New(), evt.Publisher, evt.Signal);
        }
    }

    private ISignalHistory RequireHistory()
        => context.SignalHistory ?? throw new NotSupportedException(
            $"Context for neuron '{context.Id}' does not expose signal history streaming; react with [On] methods inside neurons or attach a signal history.");
}
