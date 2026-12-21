using DigitalBrain.Runtime.Orleans.Serialization;
using Orleans;

namespace DigitalBrain.Runtime.Orleans.Neurons;

[Alias("DigitalBrain.Runtime.Orleans.Neurons.INeuronActivationGrain")]
public interface INeuronActivationGrain : IGrainWithStringKey
{
    [Alias("ActivateMountedAsync")]
    Task ActivateMountedAsync();

    [Alias("ReactAsync")]
    Task<OrleansUtf8Payload> ReactAsync(OrleansUtf8Payload stimuliPayload);

    [Alias("DeactivateMountedAsync")]
    Task DeactivateMountedAsync();
}
