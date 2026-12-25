using System.Collections.Concurrent;
using IntoChat.Neurons;

namespace IntoChat.Contracts;

public static class ContractProxyDispatch
{
    private static readonly ConcurrentDictionary<Type, Func<INeuronProxies, NeuronId, object>> Dispatchers = new();

    public static void Register<TContract>() where TContract : class
        => Dispatchers[typeof(TContract)] = static (proxies, id) => proxies.Get<TContract>(id);

    public static object Invoke(INeuronProxies proxies, Type contract, NeuronId id)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        ArgumentNullException.ThrowIfNull(contract);
        if (Dispatchers.TryGetValue(contract, out var dispatcher))
        {
            return dispatcher(proxies, id);
        }

        throw new InvalidOperationException($"No compile-time proxy dispatcher is registered for '{contract.FullName}'.");
    }
}
