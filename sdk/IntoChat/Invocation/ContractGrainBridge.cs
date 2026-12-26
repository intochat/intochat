using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Invocation;

public interface IGrainSignalSink
{
    Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default);
}

public interface IGrainBrainResolver
{
    IBrain ResolveBrain(BrainId brainId);
}

public interface IInMemoryGrainAttachable
{
    void AttachInMemory(NeuronId id, IServiceProvider services);
    Task ActivateInMemoryAsync(CancellationToken ct = default);
}

public interface IContractBridgeResolver
{
    bool TryResolve(Type contractType, NeuronId id, out object? resolved);
    bool TryResolve<TContract>(NeuronId id, out TContract? resolved) where TContract : class;
    TContract Resolve<TContract>(NeuronId id) where TContract : class;
}

public sealed class ServiceProviderContractBridgeResolver(IServiceProvider services) : IContractBridgeResolver
{
    public bool TryResolve(Type contractType, NeuronId id, out object? resolved)
        => ContractGrainBridge.TryResolve(services, contractType, id, out resolved);

    public bool TryResolve<TContract>(NeuronId id, out TContract? resolved) where TContract : class
    {
        if (ContractGrainBridge.TryResolve(services, typeof(TContract), id, out var obj) && obj is TContract typed)
        {
            resolved = typed;
            return true;
        }

        resolved = null;
        return false;
    }

    public TContract Resolve<TContract>(NeuronId id) where TContract : class
        => ContractGrainBridge.Resolve<TContract>(services, id);
}

public static class ContractGrainBridge
{
    public static Action<object, NeuronId, IServiceProvider>? InMemoryNeuronAttacher { get; set; }
    private sealed class Registration
    {
        public Func<IServiceProvider, NeuronId, object>? SiloResolver { get; init; }
        public Func<IServiceProvider, NeuronId, object>? InMemoryFactory { get; init; }
        public required bool IsStateless { get; init; }
    }

    private static readonly ConcurrentDictionary<(Type Contract, string Alias), Registration> ByContractAndAlias = new();
    private static readonly ConcurrentDictionary<Type, Registration> ByContract = new();
    private static readonly ConcurrentDictionary<Type, string> FirstAliasByContract = new();
    private static readonly ConcurrentDictionary<Type, byte> MultiAliasContracts = new();
    private static readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<(Type, NeuronId), object>> InMemoryInstances = new();

    private static Func<IServiceProvider, bool>? s_hasSiloGrainFactory;

    public static void SetSiloDetector(Func<IServiceProvider, bool> detector)
    {
        ArgumentNullException.ThrowIfNull(detector);
        s_hasSiloGrainFactory = detector;
    }

    public static void Register<TContract>(
        string alias,
        Func<IServiceProvider, NeuronId, TContract>? siloResolver,
        Func<IServiceProvider, NeuronId, TContract>? inMemoryFactory)
        where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var reg = new Registration
        {
            SiloResolver = siloResolver is null ? null : (sp, id) => siloResolver(sp, id),
            InMemoryFactory = inMemoryFactory is null ? null : (sp, id) => inMemoryFactory(sp, id),
            IsStateless = false,
        };

        TrackRegistration(typeof(TContract), alias, reg);
    }

    public static void RegisterStateless<TContract>(
        string alias,
        Func<IServiceProvider, NeuronId, TContract> factory)
        where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(factory);
        var reg = new Registration
        {
            SiloResolver = (sp, id) => factory(sp, id),
            InMemoryFactory = (sp, id) => factory(sp, id),
            IsStateless = true,
        };

        TrackRegistration(typeof(TContract), alias, reg);
    }

    private static void TrackRegistration(Type contractType, string alias, Registration reg)
    {
        ByContractAndAlias[(contractType, alias)] = reg;
        var first = FirstAliasByContract.GetOrAdd(contractType, alias);
        if (!string.Equals(first, alias, StringComparison.Ordinal))
        {
            MultiAliasContracts[contractType] = 0;
            ByContract.TryRemove(contractType, out _);
            return;
        }

        if (!MultiAliasContracts.ContainsKey(contractType))
        {
            ByContract.TryAdd(contractType, reg);
        }
    }

    public static bool IsRegistered(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) { return false; }
        foreach (var key in ByContractAndAlias.Keys)
        {
            if (string.Equals(key.Alias, alias, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsRegistered<TContract>(string alias) where TContract : class
        => !string.IsNullOrWhiteSpace(alias) && ByContractAndAlias.ContainsKey((typeof(TContract), alias));

    public static Type? FindContractType(string? aliasOrContractName)
    {
        if (string.IsNullOrWhiteSpace(aliasOrContractName)) { return null; }
        var key = aliasOrContractName.Trim();
        foreach (var entry in ByContractAndAlias.Keys)
        {
            if (string.Equals(entry.Alias, key, StringComparison.Ordinal)
                || string.Equals(entry.Contract.FullName, key, StringComparison.Ordinal)
                || string.Equals(entry.Contract.Name, key, StringComparison.Ordinal))
            {
                return entry.Contract;
            }
        }

        foreach (var contract in ByContract.Keys)
        {
            if (string.Equals(contract.FullName, key, StringComparison.Ordinal)
                || string.Equals(contract.Name, key, StringComparison.Ordinal))
            {
                return contract;
            }
        }

        return null;
    }

    public static bool TryResolve(IServiceProvider? services, Type contractType, NeuronId id, out object? resolved)
    {
        ArgumentNullException.ThrowIfNull(contractType);
        if (services is null)
        {
            resolved = null;
            return false;
        }

        if (!ByContractAndAlias.TryGetValue((contractType, id.Type), out var reg)
            && (MultiAliasContracts.ContainsKey(contractType) || !ByContract.TryGetValue(contractType, out reg)))
        {
            resolved = null;
            return false;
        }

        if (reg.IsStateless)
        {
            resolved = reg.SiloResolver!(services, id);
            return true;
        }

        if (reg.SiloResolver is not null && s_hasSiloGrainFactory is not null && s_hasSiloGrainFactory(services))
        {
            resolved = reg.SiloResolver(services, id);
            return true;
        }

        if (reg.InMemoryFactory is not null)
        {
            var cache = InMemoryInstances.GetOrCreateValue(services);
            var created = false;
            var instance = cache.GetOrAdd((contractType, id), _ =>
            {
                created = true;
                var value = reg.InMemoryFactory(services, id);
                if (value is IInMemoryGrainAttachable attachable)
                {
                    attachable.AttachInMemory(id, services);
                }
                else
                {
                    InMemoryNeuronAttacher?.Invoke(value, id, services);
                }

                return value;
            });

            if (created && instance is IInMemoryGrainAttachable newlyAttached)
            {
                // Avoid blocking inside ConcurrentDictionary.GetOrAdd (sync-over-async deadlock risk).
                var activation = newlyAttached.ActivateInMemoryAsync(CancellationToken.None);
                if (activation.IsFaulted && activation.Exception is { } fault)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fault.GetBaseException()).Throw();
                }
            }

            resolved = instance;
            return true;
        }

        resolved = null;
        return false;
    }

    public static TContract Resolve<TContract>(IServiceProvider services, NeuronId id) where TContract : class
        => TryResolve(services, typeof(TContract), id, out var resolved) && resolved is TContract typed
            ? typed
            : throw new InvalidOperationException($"No grain or neuron contract bridge is registered for '{typeof(TContract).FullName}' ({id}).");
}
