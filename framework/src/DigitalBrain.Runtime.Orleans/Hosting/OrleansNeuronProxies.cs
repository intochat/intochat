using DigitalBrain.Access;
using DigitalBrain.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Runtime.Orleans.Hosting;

/// <summary>The silo and cluster-client <see cref="INeuronProxies"/>: a typed proxy for a <see cref="NeuronId"/>.</summary>
internal sealed class OrleansNeuronProxies(IServiceProvider services) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => NeuronHosting.Get<T>(services, id);
}

/// <summary>Registers <see cref="INeuronProxies"/> for a host that is outside any neuron.</summary>
public static class NeuronProxyHosting
{
    /// <summary>Resolves neurons through the host grains. Idempotent.</summary>
    public static IServiceCollection AddNeuronProxies(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<INeuronProxies, OrleansNeuronProxies>();
        OrleansRuntimeAot.Register(services);
        return services;
    }

    /// <summary>
    /// A typed proxy from outside a neuron turn, for code that already holds the kernel-stamped <paramref name="caller"/>
    /// (an HTTP endpoint or a background worker) rather than an ambient turn.
    /// </summary>
    public static T CallAs<T>(IServiceProvider services, NeuronId id, Caller caller) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(caller);
        return NeuronHosting.ForCaller<T>(services, id, caller);
    }

    /// <summary>
    /// A typed proxy from outside a neuron turn, using the caller stamped into the request/edge scope of <paramref name="services"/>.
    /// </summary>
    public static T CallAmbient<T>(IServiceProvider services, NeuronId id) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return NeuronHosting.ForCaller<T>(services, id);
    }
}
