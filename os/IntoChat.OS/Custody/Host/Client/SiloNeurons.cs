using System.Text.Json;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Host.Orleans;

public static class SiloNeurons
{
    public static T Get<T>(IServiceProvider services, NeuronId id) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.GetRequiredService<INeuronProxies>().Get<T>(id);
    }

    public static T Get<T>(IServiceProvider services, string key) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return Get<T>(services, PlainNeuronContracts.IdOf(typeof(T), key));
    }

    public static object Get(IServiceProvider services, Type contract, NeuronId id)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(contract);
        var sink = services.GetRequiredService<IInvocationSink>();
        return NeuronProxy.Create(contract, id, sink);
    }
}

public static class OrleansNeuronProxyExtensions
{
    public static IServiceCollection AddNeuronProxies(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<INeuronProxies, OrleansNeuronProxies>();
        return services;
    }
}

public sealed class OrleansNeuronProxies(IInvocationSink sink) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => NeuronProxy.Create<T>(id, sink);
}

public interface IOrleansNeuronInvoker
{
    Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}
