using System.Globalization;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Topology;

public sealed class OrleansBrainEngine(
    BrainId brainId,
    IGrainFactory grainFactory,
    OrleansJsonCodec codec) : IBrainEngine
{
    public ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetGrain().RegisterNeuronAsync(id.ToString(), thresholdOverride).WaitAsync(ct));
    }

    public ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask<bool>(GetGrain().UnregisterNeuronAsync(id.ToString()).WaitAsync(ct));
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        ct.ThrowIfCancellationRequested();
        var payload = codec.EncodeSynapse(synapse);
        return new ValueTask(GetGrain().ConnectAsync(payload).WaitAsync(ct));
    }

    public ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask<bool>(GetGrain().DisconnectAsync(id.Value).WaitAsync(ct));
    }

    public async ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var encoded = await GetGrain().GetSynapsesAsync().WaitAsync(ct);
        var decoded = new ISynapse[encoded.Length];
        for (var i = 0; i < encoded.Length; i++)
        {
            decoded[i] = codec.DecodeSynapse(encoded[i]);
        }

        return decoded;
    }

    public async ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause,
        ReadOnlyMemory<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (impulses.IsEmpty) { return ReadOnlyMemory<ActivatedTarget>.Empty; }
        var encoded = EncodeImpulses(impulses);
        var targets = await GetGrain().StepAsync(cause.ToString(), encoded, hopDepth, maxFrontier).WaitAsync(ct);
        return DecodeTargets(targets);
    }

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetGrain().LearnAsync(cause.ToString(), outcome.Valence).WaitAsync(ct));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private IBrainGraphGrain GetGrain() => grainFactory.GetGrain<IBrainGraphGrain>(brainId.Value);

    private OrleansActiveImpulse[] EncodeImpulses(ReadOnlyMemory<ActiveImpulse> impulses)
    {
        var span = impulses.Span;
        var encoded = new OrleansActiveImpulse[span.Length];
        for (var i = 0; i < span.Length; i++)
        {
            var item = span[i];
            encoded[i] = new OrleansActiveImpulse(
                item.Impulse.Cause.ToString(),
                item.Impulse.Source?.ToString(),
                codec.EncodeSignal(item.Impulse.Signal),
                item.Activation);
        }

        return encoded;
    }

    private ActivatedTarget[] DecodeTargets(OrleansActivatedTarget[] targets)
    {
        var decoded = new ActivatedTarget[targets.Length];
        for (var i = 0; i < targets.Length; i++)
        {
            var target = targets[i];
            var signals = new Signal[target.Signals.Length];
            for (var s = 0; s < target.Signals.Length; s++)
            {
                signals[s] = codec.DecodeSignal(target.Signals[s]);
            }

            decoded[i] = new ActivatedTarget(
                NeuronId.Parse(target.NeuronId, CultureInfo.InvariantCulture),
                target.Activation,
                signals);
        }

        return decoded;
    }
}
