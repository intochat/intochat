using OrleansSdk = Orleans;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public interface INeuronHostCatalog : OrleansSdk.IGrainWithStringKey
{
    Task<string?> HostType(string neuronType);
}
