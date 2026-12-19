using DigitalBrain.Units;
using System.Reflection;
using DigitalBrain.Contracts;
using DigitalBrain.Invocation;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Runtime.Orleans.Hosting;

public static class SiloNeurons
{
    public static T Get<T>(IServiceProvider services, NeuronId id) where T : class
    {
        ArgumentNullException.ThrowIfNull(services);
        return NeuronHosting.Get<T>(services, id);
    }

    public static T Get<T>(IServiceProvider services, string fullKey) where T : class
        => Get<T>(services, IdOf(typeof(T), fullKey));

    public static object Get(IServiceProvider services, Type contract, NeuronId id)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(contract);
        return NeuronHosting.Get(services, contract, id);
    }

    public static object Get(IServiceProvider services, Type contract, string fullKey)
        => Get(services, contract, IdOf(contract, fullKey));

    public static NeuronId IdOf(Type contract, string fullKey)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullKey);
        var type = contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type
            ?? throw new ArgumentException($"{contract.Name} is not a plain neuron contract.", nameof(contract));
        var brain = BrainAddressOf(fullKey);
        var key = fullKey[(brain.Length + 1)..];
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new NeuronId(new BrainId(brain), type, key);
    }

    private static string BrainAddressOf(string fullKey)
    {
        var brain = DigitalBrain.Brains.BrainKey.BrainOf(fullKey);
        if (!BrainId.IsValid(brain) || fullKey.Length <= brain.Length + 1)
        {
            throw new ArgumentException($"'{fullKey}' names no brain: a plain neuron key is {{brain}}/{{key}}.", nameof(fullKey));
        }
        return brain;
    }

    public static void AuthorizeStreams(IServiceCollection services, Func<IServiceProvider, NeuronId, RuntimeInvocation, Task> authorize)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(authorize);
        services.AddSingleton(new NeuronStreamAuthorizer(authorize));
    }
}

internal sealed class NeuronStreamAuthorizer(Func<IServiceProvider, NeuronId, RuntimeInvocation, Task> authorize)
{
    public Task Authorize(IServiceProvider services, NeuronId id, RuntimeInvocation call) => authorize(services, id, call);
}
