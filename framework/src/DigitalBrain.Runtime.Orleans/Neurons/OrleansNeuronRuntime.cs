using System.Runtime.CompilerServices;
using DigitalBrain.Neurons;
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

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        ct.ThrowIfCancellationRequested();
        var array = stimuli as SignalEnvelope[] ?? [.. stimuli];
        var payload = codec.Encode(array);
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(targetId.ToString());
        var response = await grain.ReactAsync(payload).WaitAsync(ct);
        var emitted = codec.Decode<Signal[]>(response);
        foreach (var signal in emitted)
        {
            ct.ThrowIfCancellationRequested();
            yield return signal;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in registry.GetRegisteredIds())
        {
            _ = await UnmountAsync(id, CancellationToken.None);
        }
    }
}
