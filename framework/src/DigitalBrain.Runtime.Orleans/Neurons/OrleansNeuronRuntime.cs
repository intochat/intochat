using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Neurons;

public sealed class OrleansNeuronRuntime(
    IGrainFactory grainFactory,
    OrleansNeuronRegistry registry,
    OrleansJsonCodec codec) : INeuronRuntime
{
    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        ct.ThrowIfCancellationRequested();
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(neuron.Id.ToString());
        if (registry.HasFactory(neuron.Id.Type))
        {
            await grain.ActivateAsync().WaitAsync(ct);
            return;
        }

        registry.Register(neuron);
        try
        {
            await grain.ActivateAsync().WaitAsync(ct);
        }
        catch
        {
            _ = registry.Unregister(neuron.Id);
            throw;
        }
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(id.ToString());
        var deactivated = await grain.DeactivateAsync().WaitAsync(ct);
        var unregistered = registry.Unregister(id);
        return deactivated || unregistered;
    }

    public async ValueTask<IReadOnlyList<Signal>> ExecuteAsync(
        NeuronId id,
        ReadOnlyMemory<Signal> signals,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var encoded = EncodeSignals(signals);
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(id.ToString());
        OrleansTypedPayload[] response;
        if (ct.CanBeCanceled)
        {
            var gcts = new GrainCancellationTokenSource();
            using var reg = ct.Register(() => _ = CancelAndDisposeAsync(gcts));
            try
            {
                response = await grain.ExecuteAsync(encoded, gcts.Token).WaitAsync(ct);
            }
            finally
            {
                if (!ct.IsCancellationRequested)
                {
                    gcts.Dispose();
                }
            }
        }
        else
        {
            response = await grain.ExecuteAsync(encoded).WaitAsync(ct);
        }

        return DecodeSignals(response);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in registry.GetRegisteredIds())
        {
            _ = await UnmountAsync(id, CancellationToken.None);
        }
    }

    private OrleansTypedPayload[] EncodeSignals(ReadOnlyMemory<Signal> signals)
    {
        var span = signals.Span;
        var encoded = new OrleansTypedPayload[span.Length];
        for (var i = 0; i < span.Length; i++)
        {
            encoded[i] = codec.EncodeSignal(span[i]);
        }

        return encoded;
    }

    private Signal[] DecodeSignals(OrleansTypedPayload[] payloads)
    {
        var decoded = new Signal[payloads.Length];
        for (var i = 0; i < payloads.Length; i++)
        {
            decoded[i] = codec.DecodeSignal(payloads[i]);
        }

        return decoded;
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
}
