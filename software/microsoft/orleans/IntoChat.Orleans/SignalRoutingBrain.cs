using System.Runtime.CompilerServices;
using IntoChat.Neurons;

namespace IntoChat.Orleans;

internal sealed class SignalRoutingBrain(
    IBrain inner,
    IReadOnlyList<IBrainSignalResponder> responders) : IBrain
{
    public BrainId Id => inner.Id;

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => inner.GetSynapsesAsync(ct);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
        => inner.ConnectAsync(synapse, ct);

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
        => inner.DisconnectAsync(id, ct);

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (FindResponder(signal) is { } responder)
        {
            _ = await responder.HandleAsync(inner.Id, this, signal, ct).ConfigureAwait(false);
            return CauseId.New();
        }

        return await inner.SendAsync(signal, ct).ConfigureAwait(false);
    }

    public ValueTask<CauseId> SendAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => inner.SendAsync(target, signal, ct);

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(Signal request, CancellationToken ct = default)
        where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        if (FindResponder(request) is { } responder)
        {
            var reply = await responder.HandleAsync(inner.Id, this, request, ct).ConfigureAwait(false);
            if (reply is TReply typed)
            {
                return new Impulse<TReply>(CauseId.New(), null, typed);
            }
        }

        return await inner.AskAsync<TReply>(request, ct).ConfigureAwait(false);
    }

    public ValueTask<Impulse<TReply>> AskAsync<TReply>(NeuronId target, Signal request, CancellationToken ct = default)
        where TReply : Signal
        => inner.AskAsync<TReply>(target, request, ct);

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        if (FindResponder(signal) is { } responder)
        {
            var reply = await responder.HandleAsync(inner.Id, this, signal, ct).ConfigureAwait(false);
            if (reply is not null)
            {
                yield return new Impulse<Signal>(CauseId.New(), null, reply);
            }

            yield break;
        }

        await foreach (var impulse in inner.PropagateAsync(signal, ct).WithCancellation(ct).ConfigureAwait(false))
        {
            yield return impulse;
        }
    }

    public IAsyncEnumerable<Impulse<Signal>> PropagateAsync(NeuronId target, Signal signal, CancellationToken ct = default)
        => inner.PropagateAsync(target, signal, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default)
        where TSignal : Signal
        => inner.On<TSignal>(ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(NeuronTarget source, CancellationToken ct = default)
        where TSignal : Signal
        => inner.On<TSignal>(source, ct);

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
        => inner.LearnAsync(cause, outcome, ct);

    public T Get<T>(NeuronId id) where T : class
        => inner.Get<T>(id);

    public ValueTask DisposeAsync()
        => inner.DisposeAsync();

    private IBrainSignalResponder? FindResponder(Signal signal)
    {
        for (var i = 0; i < responders.Count; i++)
        {
            if (responders[i].CanHandle(signal))
            {
                return responders[i];
            }
        }

        return null;
    }
}
