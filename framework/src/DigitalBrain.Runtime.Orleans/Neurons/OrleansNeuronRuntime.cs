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
        registry.Register(neuron);
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(neuron.Id.ToString());
        await grain.ActivateMountedAsync();
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!registry.Unregister(id))
        {
            return false;
        }

        var grain = grainFactory.GetGrain<INeuronActivationGrain>(id.ToString());
        await grain.DeactivateMountedAsync();
        return true;
    }

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        var array = stimuli as SignalEnvelope[] ?? [.. stimuli];
        var payload = codec.Encode(array);
        var grain = grainFactory.GetGrain<INeuronActivationGrain>(targetId.ToString());
        var response = await grain.ReactAsync(payload);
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
