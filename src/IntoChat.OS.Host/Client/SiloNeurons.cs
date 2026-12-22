using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Neurons;
using IntoChat.OS.Host.Persistence;
using IntoChat.OS.Host.Runtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DigitalBrain.Runtime.Orleans.Hosting;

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
        services.TryAddSingleton<IInvocationSink, OrleansNeuronInvocationSink>();
        services.TryAddSingleton<INeuronProxies, OrleansNeuronProxies>();
        services.AddIntoChatDigitalBrainRuntime();
        return services;
    }
}

internal sealed class OrleansNeuronProxies(IInvocationSink sink) : INeuronProxies
{
    public T Get<T>(NeuronId id) where T : class => NeuronProxy.Create<T>(id, sink);
}

internal sealed class OrleansNeuronInvocationSink(
    IServiceProvider services,
    IGrainFactory? grainFactory = null) : IInvocationSink
{
    public async Task<JsonElement?> Invoke(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        cancellationToken.ThrowIfCancellationRequested();

        if (grainFactory is not null)
        {
            var grain = grainFactory.GetGrain<INeuronActivationGrain>(target.ToString());
            var stateGrain = grainFactory.GetGrain<INeuronPersistentStateGrain>(target.ToString());
            _ = grain;
            _ = stateGrain;
        }

        var handler = services.GetService<IOrleansNeuronInvoker>();
        if (handler is not null)
        {
            return await handler.InvokeAsync(target, call, cancellationToken);
        }

        throw new NotSupportedException(
            $"No {nameof(IOrleansNeuronInvoker)} is registered to execute '{call.Contract}.{call.Method}' on '{target}'.");
    }

    public Task Post(NeuronId target, RuntimeInvocation call)
        => Invoke(target, call, CancellationToken.None);

    public async IAsyncEnumerable<JsonElement> Stream(
        NeuronId target,
        RuntimeInvocation call,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (services.GetService<IOrleansNeuronInvoker>() is IOrleansNeuronStreamInvoker streamInvoker)
        {
            await foreach (var item in streamInvoker.StreamAsync(target, call, cancellationToken))
            {
                yield return item;
            }

            yield break;
        }

        var result = await Invoke(target, call, cancellationToken);
        if (result is { } element)
        {
            yield return element;
        }
    }
}

public interface IOrleansNeuronInvoker
{
    Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken);
}
