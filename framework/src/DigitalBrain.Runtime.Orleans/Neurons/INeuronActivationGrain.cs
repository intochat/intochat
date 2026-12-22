using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Neurons;

[Alias("DigitalBrain.Runtime.Orleans.Neurons.INeuronActivationGrain")]
public interface INeuronActivationGrain : IGrainWithStringKey
{
    [Alias("ActivateAsync")]
    Task ActivateAsync();

    [Alias("ReactAsync")]
    Task<OrleansUtf8Payload> ReactAsync(OrleansUtf8Payload stimuliPayload);

    [Alias("DeactivateAsync")]
    Task<bool> DeactivateAsync();
}
