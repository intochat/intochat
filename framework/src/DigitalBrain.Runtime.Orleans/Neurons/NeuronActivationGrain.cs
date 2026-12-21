using System.Globalization;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Neurons;

[BrainAffinePlacement]
public sealed class NeuronActivationGrain(
    OrleansNeuronRegistry registry,
    IServiceProvider services,
    OrleansJsonCodec codec) : Grain, INeuronActivationGrain
{
    private NeuronId _neuronId;
    private INeuron? _mounted;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _neuronId = NeuronId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        return base.OnActivateAsync(cancellationToken);
    }

    public async Task ActivateMountedAsync()
    {
        if (!registry.TryResolve(_neuronId, services, out var neuron))
        {
            throw new InvalidOperationException($"Neuron '{_neuronId}' is not registered in OrleansNeuronRegistry.");
        }

        await MountCoreAsync(neuron);
    }

    public async Task<OrleansUtf8Payload> ReactAsync(OrleansUtf8Payload stimuliPayload)
    {
        if (_mounted is null)
        {
            if (!registry.TryResolve(_neuronId, services, out var neuron))
            {
                return codec.Encode(Array.Empty<Signal>());
            }

            await MountCoreAsync(neuron);
        }

        var stimuli = codec.Decode<SignalEnvelope[]>(stimuliPayload);
        var emitted = new List<Signal>();
        await foreach (var signal in _mounted!.ReactAsync(stimuli, CancellationToken.None))
        {
            emitted.Add(signal);
        }

        return codec.Encode(emitted.ToArray());
    }

    public async Task DeactivateMountedAsync()
    {
        if (_mounted is not null)
        {
            var current = _mounted;
            _mounted = null;
            await current.OnDeactivatedAsync(CancellationToken.None);
        }

        DeactivateOnIdle();
    }

    private async Task MountCoreAsync(INeuron neuron)
    {
        if (_mounted is not null)
        {
            var previous = _mounted;
            _mounted = null;
            await previous.OnDeactivatedAsync(CancellationToken.None);
        }

        await neuron.OnActivatedAsync(CancellationToken.None);
        _mounted = neuron;
    }
}
