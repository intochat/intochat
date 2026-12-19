using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal sealed class OrleansNeuronProxies(IServiceProvider services) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => NeuronHosting.Get<T>(services, id);
}

public static class NeuronProxyHosting
{
    public static IServiceCollection AddNeuronProxies(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<INeuronProxies, OrleansNeuronProxies>();
        OrleansRuntimeAot.Register(services);
        return services;
    }

    public static T CallAs<T>(IServiceProvider services, NeuronId id, Caller caller) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(caller);
        return NeuronHosting.ForCaller<T>(services, id, caller);
    }

    public static T CallAmbient<T>(IServiceProvider services, NeuronId id) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return NeuronHosting.ForCaller<T>(services, id);
    }
}
