using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using DigitalBrain;

namespace IntoChat.Invocation;

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class GrainContractAttribute(Type contractType, string alias) : Attribute
{
    public Type ContractType { get; } = contractType ?? throw new ArgumentNullException(nameof(contractType));
    public string Alias { get; } = alias ?? throw new ArgumentNullException(nameof(alias));
}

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

public static class ContractGrainBridge
{
    private sealed record Registration(
        Func<IServiceProvider, NeuronId, object>? SiloResolver,
        Func<IServiceProvider, NeuronId, object>? InMemoryFactory,
        bool IsStateless);

    private static readonly ConcurrentDictionary<(Type Contract, string Alias), Registration> ByContractAndAlias = new();
    private static readonly ConcurrentDictionary<Type, Registration> ByContract = new();
    private static readonly ConditionalWeakTable<IBrain, IServiceProvider> BrainServices = new();
    private static readonly ConditionalWeakTable<IServiceProvider, ConcurrentDictionary<(Type, NeuronId), object>> InMemoryInstances = new();
    private static readonly AsyncLocal<IServiceProvider?> AmbientServices = new();

    private static Func<IServiceProvider, bool>? s_hasSiloGrainFactory;

    public static void SetSiloDetector(Func<IServiceProvider, bool> detector)
    {
        ArgumentNullException.ThrowIfNull(detector);
        s_hasSiloGrainFactory = detector;
    }

    public static void BindBrain(IBrain brain, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(services);
        BrainServices.AddOrUpdate(brain, services);
    }

    public static IDisposable EnterAmbientServices(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var prior = AmbientServices.Value;
        AmbientServices.Value = services;
        return new AmbientScope(prior);
    }

    public static void Register<TContract>(
        string alias,
        Func<IServiceProvider, NeuronId, TContract>? siloResolver,
        Func<IServiceProvider, NeuronId, TContract>? inMemoryFactory)
        where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var reg = new Registration(
            siloResolver is null ? null : (sp, id) => siloResolver(sp, id),
            inMemoryFactory is null ? null : (sp, id) => inMemoryFactory(sp, id),
            IsStateless: false);

        ByContractAndAlias[(typeof(TContract), alias)] = reg;
        ByContract.TryAdd(typeof(TContract), reg);
    }

    public static void RegisterStateless<TContract>(
        string alias,
        Func<IServiceProvider, NeuronId, TContract> factory)
        where TContract : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        ArgumentNullException.ThrowIfNull(factory);
        var reg = new Registration(
            (sp, id) => factory(sp, id),
            (sp, id) => factory(sp, id),
            IsStateless: true);

        ByContractAndAlias[(typeof(TContract), alias)] = reg;
        ByContract.TryAdd(typeof(TContract), reg);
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
            && !ByContract.TryGetValue(contractType, out reg))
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

    public static TContract ResolveForBrain<TContract>(IBrain brain, NeuronId id) where TContract : class
    {
        ArgumentNullException.ThrowIfNull(brain);
        if (!BrainServices.TryGetValue(brain, out var services))
        {
            services = AmbientServices.Value;
        }

        if (services is null)
        {
            throw new InvalidOperationException(
                $"No IServiceProvider is bound to brain '{brain.Id}' for resolving '{typeof(TContract).FullName}' ({id}).");
        }

        return Resolve<TContract>(services, id);
    }

    private sealed class AmbientScope(IServiceProvider? prior) : IDisposable
    {
        public void Dispose() => AmbientServices.Value = prior;
    }
}
