using System.Runtime.CompilerServices;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Sdk.Identity.Access;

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

        if (services.GetService<ICallerAmbient>()?.Current is not { RemoteVerified: true }
            && services.GetService<IBrainTransport>() is { } transport
            && transport.IsRemote(id.Brain))
        {
            return NeuronProxy.Create(contract, id, new RemoteBrainTransportSink(transport));
        }

        if (ContractGrainBridge.TryResolve(services, contract, id, out var bridged) && bridged is not null)
        {
            return bridged;
        }

        if (services.GetService<IInvocationSink>() is { } sink)
        {
            return NeuronProxy.Create(contract, id, sink);
        }

        throw new InvalidOperationException($"No grain or service contract bridge is registered for '{contract.FullName}' ({id}).");
    }
}

public static class OrleansNeuronProxyExtensions
{
    public static IServiceCollection AddNeuronProxies(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IContractBridgeResolver, ServiceProviderContractBridgeResolver>();
        services.TryAddSingleton<INeuronProxies, OrleansNeuronProxies>();
        return services;
    }
}

public sealed class OrleansNeuronProxies(IServiceProvider services) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => (T)SiloNeurons.Get(services, typeof(T), id);

    public object Get(Type contract, NeuronId id) => SiloNeurons.Get(services, contract, id);
}

internal sealed class RemoteBrainTransportSink(IBrainTransport transport) : IInvocationSink
{
    public Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
        => transport.InvokeRemoteAsync(target, call, cancellationToken);

    public Task Post(NeuronId target, RuntimeInvocation call)
        => transport.PostRemoteAsync(target, call);

    public async IAsyncEnumerable<JsonElement> Stream(
        NeuronId target,
        RuntimeInvocation call,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var result = await transport.InvokeRemoteAsync(target, call, cancellationToken).ConfigureAwait(false);
        if (result is { } element)
        {
            yield return element;
        }
    }
}
