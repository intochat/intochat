using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Neurons;

[Alias("DigitalBrain.Runtime.Orleans.Neurons.INeuronActivationGrain")]
public interface INeuronActivationGrain : IGrainWithStringKey
{
    [Alias("ActivateAsync")]
    Task ActivateAsync();

    [Alias("ExecuteAsync")]
    Task<OrleansTypedPayload[]> ExecuteAsync(OrleansTypedPayload[] signals);

    [Alias("ExecuteCancellableAsync")]
    Task<OrleansTypedPayload[]> ExecuteAsync(OrleansTypedPayload[] signals, GrainCancellationToken cancellationToken);

    [Alias("DeactivateAsync")]
    Task<bool> DeactivateAsync();
}
