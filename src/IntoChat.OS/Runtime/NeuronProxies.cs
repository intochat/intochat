using DigitalBrain.Contracts;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Runtime;

public static class NeuronProxies
{
    public static T Get<T>(this INeuronProxies proxies, string osFullKey) where T : class
    {
        ArgumentNullException.ThrowIfNull(proxies);
        return proxies.Get<T>(PlainNeuronContracts.IdOf(typeof(T), osFullKey));
    }
}
