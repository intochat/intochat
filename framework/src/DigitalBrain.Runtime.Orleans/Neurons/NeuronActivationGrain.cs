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

    public async Task ActivateAsync()
    {
        var neuron = ResolveOrThrow();
        await MountCoreAsync(neuron, CancellationToken.None);
    }

    public Task<OrleansTypedPayload[]> ExecuteAsync(OrleansTypedPayload[] signals)
        => ExecuteCoreAsync(signals, CancellationToken.None);

    public Task<OrleansTypedPayload[]> ExecuteAsync(
        OrleansTypedPayload[] signals,
        GrainCancellationToken cancellationToken)
        => ExecuteCoreAsync(signals, cancellationToken.CancellationToken);

    private async Task<OrleansTypedPayload[]> ExecuteCoreAsync(OrleansTypedPayload[] signals, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_mounted is null)
        {
            var neuron = ResolveOrThrow();
            await MountCoreAsync(neuron, ct);
        }

        var decoded = new Signal[signals.Length];
        for (var i = 0; i < signals.Length; i++)
        {
            decoded[i] = codec.DecodeSignal(signals[i]);
        }

        var emitted = new List<OrleansTypedPayload>();
        await foreach (var signal in _mounted!.ProcessAsync(decoded, ct))
        {
            emitted.Add(codec.EncodeSignal(signal));
        }

        return [.. emitted];
    }

    public async Task<bool> DeactivateAsync()
    {
        var wasActive = _mounted is not null;
        if (_mounted is not null)
        {
            var current = _mounted;
            _mounted = null;
            await current.OnDeactivatedAsync(CancellationToken.None);
        }

        var unregistered = registry.Unregister(_neuronId);
        DeactivateOnIdle();
        return wasActive || unregistered;
    }

    public override async Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        if (_mounted is not null)
        {
            var current = _mounted;
            _mounted = null;
            await current.OnDeactivatedAsync(cancellationToken);
        }

        _ = registry.Unregister(_neuronId);
        await base.OnDeactivateAsync(reason, cancellationToken);
    }

    private INeuron ResolveOrThrow()
        => registry.TryResolve(_neuronId, services, out var neuron)
            ? neuron
            : throw new InvalidOperationException($"Neuron '{_neuronId}' is not registered in OrleansNeuronRegistry.");

    private async Task MountCoreAsync(INeuron neuron, CancellationToken ct)
    {
        if (_mounted is not null)
        {
            var previous = _mounted;
            _mounted = null;
            await previous.OnDeactivatedAsync(ct);
        }

        await neuron.OnActivatedAsync(ct);
        _mounted = neuron;
    }
}
