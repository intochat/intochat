using System.Globalization;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Neurons;

[BrainAffinePlacement]
public sealed class NeuronActivationGrain(
    OrleansNeuronRegistry registry,
    IServiceProvider services,
    OrleansJsonCodec codec) : Grain, INeuronActivationGrain
{
    private readonly OrleansNeuronRegistry _registry = registry ?? throw new ArgumentNullException(nameof(registry));
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    private NeuronId _neuronId;
    private INeuron? _mounted;
    private bool _activated;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _neuronId = NeuronId.Parse(this.GetPrimaryKeyString(), CultureInfo.InvariantCulture);
        return base.OnActivateAsync(cancellationToken);
    }

    public async Task ActivateMountedAsync()
    {
        if (!_registry.TryResolve(_neuronId, _services, out var neuron))
        {
            throw new InvalidOperationException($"Neuron '{_neuronId}' is not registered in OrleansNeuronRegistry.");
        }

        if (_activated && _mounted is not null)
        {
            await _mounted.OnDeactivatedAsync(CancellationToken.None);
        }

        _mounted = neuron;
        await neuron.OnActivatedAsync(CancellationToken.None);
        _activated = true;
    }

    public async Task<OrleansUtf8Payload> ReactAsync(OrleansUtf8Payload stimuliPayload)
    {
        if (!_activated || _mounted is null)
        {
            if (!_registry.TryResolve(_neuronId, _services, out _)) { return _codec.Encode(Array.Empty<Signal>()); }
            await ActivateMountedAsync();
        }

        var stimuli = _codec.Decode<SignalEnvelope[]>(stimuliPayload);
        var emitted = new List<Signal>();
        await foreach (var signal in _mounted!.ReactAsync(stimuli, CancellationToken.None))
        {
            emitted.Add(signal);
        }

        return _codec.Encode(emitted.ToArray());
    }

    public async Task DeactivateMountedAsync()
    {
        if (_activated && _mounted is not null)
        {
            _activated = false;
            var current = _mounted;
            _mounted = null;
            await current.OnDeactivatedAsync(CancellationToken.None);
        }

        DeactivateOnIdle();
    }
}
