using System.Globalization;
using System.Runtime.CompilerServices;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Topology;

public sealed class OrleansBrain : IBrain
{
    private readonly IGrainFactory _grainFactory;
    private readonly INeuronRuntime _neuronRuntime;
    private readonly ISignalStream _signalStream;
    private readonly OrleansJsonCodec _codec;

    public OrleansBrain(
        BrainId id,
        IGrainFactory grainFactory,
        INeuronRuntime neuronRuntime,
        ISignalStream signalStream,
        OrleansJsonCodec codec)
    {
        if (id.IsEmpty) { throw new ArgumentException("Brain requires a valid BrainId.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(grainFactory);
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        ArgumentNullException.ThrowIfNull(signalStream);
        ArgumentNullException.ThrowIfNull(codec);
        Id = id;
        _grainFactory = grainFactory;
        _neuronRuntime = neuronRuntime;
        _signalStream = signalStream;
        _codec = codec;
    }

    public BrainId Id { get; }

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (neuron.Id.Brain != Id)
        {
            throw new ArgumentException($"Neuron '{neuron.Id}' does not belong to brain '{Id}'.", nameof(neuron));
        }

        await _neuronRuntime.MountAsync(neuron, ct);
        try
        {
            await GetGrain().RegisterNeuronAsync(neuron.Id.ToString(), null).WaitAsync(ct);
        }
        catch
        {
            _ = await _neuronRuntime.UnmountAsync(neuron.Id, CancellationToken.None);
            throw;
        }
    }

    public async ValueTask UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _ = await GetGrain().UnregisterNeuronAsync(id.ToString()).WaitAsync(ct);
        _ = await _neuronRuntime.UnmountAsync(id, ct);
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetGrain().ConnectAsync(_codec.EncodeSynapse(synapse)).WaitAsync(ct));
    }

    public ValueTask DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetGrain().DisconnectAsync(id.Value).WaitAsync(ct));
    }

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var encoded = await GetGrain().GetSynapsesAsync().WaitAsync(ct);
        var decoded = new ISynapse[encoded.Length];
        for (var i = 0; i < encoded.Length; i++)
        {
            decoded[i] = _codec.DecodeSynapse(encoded[i]);
        }

        return decoded;
    }

    public async ValueTask<CauseId> SendAsync(Signal signal, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        var encoded = _codec.EncodeSignal(signal);
        var cause = await InvokeWithCancellationAsync(gct => GetGrain().SendAsync(encoded, gct), () => GetGrain().SendAsync(encoded), ct);
        return CauseId.Parse(cause, CultureInfo.InvariantCulture);
    }

    public async ValueTask<Impulse<TReply>> AskAsync<TReply>(
        Signal request,
        CancellationToken ct = default) where TReply : Signal
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var encoded = _codec.EncodeSignal(request);
        var replyType = SignalName.Of<TReply>();
        var wire = await InvokeWithCancellationAsync(
            gct => GetGrain().AskAsync(encoded, replyType, gct),
            () => GetGrain().AskAsync(encoded, replyType),
            ct);
        var impulse = DecodeWireImpulse(wire);
        return impulse.Signal is TReply typed
            ? new Impulse<TReply>(impulse.Cause, impulse.Source, typed)
            : throw new InvalidOperationException($"Expected reply '{replyType}' but received '{SignalName.Of(impulse.Signal)}'.");
    }

    public async IAsyncEnumerable<Impulse<Signal>> PropagateAsync(
        Signal signal,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(signal);
        ct.ThrowIfCancellationRequested();
        var encoded = _codec.EncodeSignal(signal);
        var items = await InvokeWithCancellationAsync(
            gct => GetGrain().PropagateAsync(encoded, gct),
            () => GetGrain().PropagateAsync(encoded),
            ct);
        for (var i = 0; i < items.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            yield return DecodeWireImpulse(items[i]);
        }
    }

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(CancellationToken ct = default) where TSignal : Signal
        => _signalStream.SubscribeAsync<TSignal>(Id, NeuronTarget.All, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        NeuronTarget source,
        CancellationToken ct = default) where TSignal : Signal
        => _signalStream.SubscribeAsync<TSignal>(Id, source, ct);

    public IAsyncEnumerable<Impulse<TSignal>> On<TSignal>(
        INeuron source,
        CancellationToken ct = default) where TSignal : Signal
    {
        ArgumentNullException.ThrowIfNull(source);
        return _signalStream.SubscribeAsync<TSignal>(Id, (NeuronTarget)source.Id, ct);
    }

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetGrain().LearnAsync(cause.ToString(), outcome.Valence).WaitAsync(ct));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private IBrainGraphGrain GetGrain() => _grainFactory.GetGrain<IBrainGraphGrain>(Id.Value);

    private static async Task<T> InvokeWithCancellationAsync<T>(
        Func<GrainCancellationToken, Task<T>> cancellableCall,
        Func<Task<T>> call,
        CancellationToken ct)
    {
        if (!ct.CanBeCanceled)
        {
            return await call();
        }

        var gcts = new GrainCancellationTokenSource();
        using var reg = ct.Register(() => _ = CancelAndDisposeAsync(gcts));
        try
        {
            return await cancellableCall(gcts.Token).WaitAsync(ct);
        }
        finally
        {
            if (!ct.IsCancellationRequested)
            {
                gcts.Dispose();
            }
        }
    }

    private static async Task CancelAndDisposeAsync(GrainCancellationTokenSource gcts)
    {
        try
        {
            await gcts.Cancel();
        }
        finally
        {
            gcts.Dispose();
        }
    }

    private Impulse<Signal> DecodeWireImpulse(OrleansWireImpulse wire)
    {
        var cause = CauseId.Parse(wire.CauseId, CultureInfo.InvariantCulture);
        NeuronId? source = wire.SourceNeuronId is not null
            ? NeuronId.Parse(wire.SourceNeuronId, CultureInfo.InvariantCulture)
            : null;
        return new Impulse<Signal>(cause, source, _codec.DecodeSignal(wire.Signal));
    }
}
