using System.Runtime.CompilerServices;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Serialization;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Neurons;

public sealed class OrleansNeuronRuntime(
    IGrainFactory grainFactory,
    OrleansNeuronRegistry registry,
    OrleansJsonCodec codec) : INeuronRuntime
{
    private readonly IGrainFactory _grainFactory = grainFactory ?? throw new ArgumentNullException(nameof(grainFactory));
    private readonly OrleansNeuronRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));

    public async ValueTask MountAsync(INeuron neuron, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        ct.ThrowIfCancellationRequested();
        _registry.Register(neuron);
        var grain = _grainFactory.GetGrain<INeuronActivationGrain>(neuron.Id.ToString());
        await grain.ActivateMountedAsync();
    }

    public async ValueTask<bool> UnmountAsync(NeuronId id, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_registry.Unregister(id))
        {
            return false;
        }

        var grain = _grainFactory.GetGrain<INeuronActivationGrain>(id.ToString());
        await grain.DeactivateMountedAsync();
        return true;
    }

    public async IAsyncEnumerable<Signal> DispatchAsync(
        NeuronId targetId,
        IReadOnlyList<SignalEnvelope> stimuli,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimuli);
        if (!_registry.TryGet(targetId, out _))
        {
            yield break;
        }

        var array = stimuli as SignalEnvelope[] ?? [.. stimuli];
        var payload = _codec.Encode(array);
        var grain = _grainFactory.GetGrain<INeuronActivationGrain>(targetId.ToString());
        var response = await grain.ReactAsync(payload);
        var emitted = _codec.Decode<Signal[]>(response);
        foreach (var signal in emitted)
        {
            ct.ThrowIfCancellationRequested();
            yield return signal;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var id in _registry.GetRegisteredIds())
        {
            _ = await UnmountAsync(id, CancellationToken.None);
        }
    }
}
