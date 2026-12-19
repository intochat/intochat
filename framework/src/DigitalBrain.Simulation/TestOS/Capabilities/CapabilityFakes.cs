using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Confirmation;
using DigitalBrain.Limits;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public sealed class CapabilityFakes
{
    private readonly ConcurrentDictionary<(Type Contract, string Name), object> _bound = new();
    private readonly Lock _gate = new();
    private List<(Type Contract, string Name)> _order = [];

    public IReadOnlyList<CapabilityId> Bound => [.. Order.Select(key => IdOf(key.Contract)).Distinct()];

    private List<(Type Contract, string Name)> Order => Volatile.Read(ref _order);

    public static CapabilityId IdOf(Type contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var attribute = contract.IsInterface ? contract.GetCustomAttribute<CapabilityAttribute>(inherit: false) : null;
        return attribute is null
            ? throw new ArgumentException($"{contract.FullName} is not a capability contract: mark the interface [Capability(name, version)].", nameof(contract))
            : attribute.Id;
    }

    public CapabilityFakes Bind<TCapability>(string name, TCapability fake) where TCapability : class
    {
        ArgumentNullException.ThrowIfNull(fake);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var id = IdOf(typeof(TCapability));
        lock (_gate)
        {
            if (!_bound.TryAdd((typeof(TCapability), name), fake))
            {
                throw new ArgumentException($"Capability {id} is already bound under the name '{name}'.", nameof(name));
            }
            _order = [.. _order, (typeof(TCapability), name)];
        }
        return this;
    }

    internal bool Unbind<TCapability>(string name) where TCapability : class
    {
        lock (_gate)
        {
            if (!_bound.TryRemove((typeof(TCapability), name), out _)) { return false; }
            _order = [.. _order.Where(key => key != (typeof(TCapability), name))];
            return true;
        }
    }

    public bool IsBound(CapabilityId capability) => Order.Any(key => IdOf(key.Contract) == capability);

    public TCapability Resolve<TCapability>(string name) where TCapability : class
        => _bound.TryGetValue((typeof(TCapability), name), out var fake)
            ? (TCapability)fake
            : throw new CapabilityNotBoundException(IdOf(typeof(TCapability)), name);

    public TCapability Resolve<TCapability>() where TCapability : class => (TCapability)Resolve(typeof(TCapability));

    public IReadOnlyList<TCapability> All<TCapability>() where TCapability : class => (TCapability[])All(typeof(TCapability));

    public IReadOnlyList<string> Names<TCapability>() where TCapability : class
        => [.. Order.Where(key => key.Contract == typeof(TCapability)).Select(key => key.Name)];

    internal object? Find(Type contract, string name) => _bound.TryGetValue((contract, name), out var fake) ? fake : null;

    internal object Resolve(Type contract)
    {
        var names = Order.Where(key => key.Contract == contract).ToList();
        return names.Count switch
        {
            0 => throw new CapabilityNotBoundException(IdOf(contract), null),
            1 => _bound[names[0]],
            _ => throw new InvalidOperationException(
                $"Capability {IdOf(contract)} is bound {names.Count} times ({string.Join(", ", names.Select(key => key.Name))}); take IReadOnlyList<{contract.Name}> or resolve by name."),
        };
    }

    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Capability interface arrays are preserved by AotPreservationGenerator or used in JIT TestOS simulation.")]
    internal Array All(Type contract)
    {
        _ = IdOf(contract);
        var fakes = Order.Where(key => key.Contract == contract).Select(key => _bound[key]).ToArray();
        var typed = Array.CreateInstance(contract, fakes.Length);
        Array.Copy(fakes, typed, fakes.Length);
        return typed;
    }

    internal static bool IsContract(Type type) => type.IsInterface && type.IsDefined(typeof(CapabilityAttribute), inherit: false);

    internal static Type? ListedContract(Type type)
    {
        if (type.IsArray) { return IsContract(type.GetElementType()!) ? type.GetElementType() : null; }
        if (!type.IsGenericType) { return null; }
        var definition = type.GetGenericTypeDefinition();
        var element = type.GetGenericArguments()[0];
        return (definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyList<>) || definition == typeof(IReadOnlyCollection<>)) && IsContract(element)
            ? element
            : null;
    }
}

public sealed class CapabilityNotBoundException(CapabilityId capability, string? name, string? requiredBy = null)
    : InvalidOperationException(Describe(capability, name, requiredBy))
{
    public CapabilityId Capability { get; } = capability;

    public string? Name { get; } = name;

    private static string Describe(CapabilityId capability, string? name, string? requiredBy)
        => (requiredBy is null ? string.Empty : $"{requiredBy} requires capability {capability}, but ")
            + (name is null ? $"capability {capability} is not bound" : $"capability {capability} is not bound under the name '{name}'")
            + " in this TestOS; bind a fake with TestOS.With<TCapability>(...).";
}

internal sealed class TestOSServices(
    CapabilityFakes fakes,
    IServiceProvider inner,
    IInstallHooks hooks,
    ISynapseCatalogSource catalog,
    Func<IReadOnlyList<ActionDescriptor>> actions,
    Func<IUnitLoader>? loader = null,
    Func<UnitResolver>? resolver = null,
    Func<LiveBindings>? live = null,
    Func<SynapseCompiler>? compiler = null,
    Func<ISynapseHost>? host = null,
    Func<ConfirmationPolicies>? confirmationPolicies = null,
    IAskProgress? askProgress = null,
    EdgeAuthority? edge = null,
    ICallerAmbient? callers = null,
    INeuronProxies? proxies = null)
    : IServiceProvider, ICapabilityBroker
{
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(ICapabilityBroker)) { return this; }
        if (serviceType == typeof(CapabilityFakes)) { return fakes; }
        if (serviceType == typeof(ISynapseCatalogSource)) { return catalog; }
        if (serviceType == typeof(EdgeAuthority)) { return inner.GetService(serviceType) ?? edge; }
        if (serviceType == typeof(ICallerAmbient)) { return inner.GetService(serviceType) ?? callers; }
        if (serviceType == typeof(INeuronProxies)) { return inner.GetService(serviceType) ?? proxies; }
        if (serviceType == typeof(IAskProgress) || serviceType == typeof(AskProgressHub)) { return inner.GetService(serviceType) ?? askProgress; }
        if (serviceType == typeof(IReadOnlyList<ActionDescriptor>)) { return inner.GetService(serviceType) ?? actions(); }
        if (serviceType == typeof(IInstallHooks)) { return inner.GetService(serviceType) ?? hooks; }
        if (serviceType == typeof(IUnitLoader) || serviceType == typeof(UnitLoader)) { return inner.GetService(serviceType) ?? loader?.Invoke(); }
        if (serviceType == typeof(UnitResolver) || serviceType == typeof(IUnitResolver)) { return inner.GetService(serviceType) ?? resolver?.Invoke(); }
        if (serviceType == typeof(LiveBindings)) { return inner.GetService(serviceType) ?? live?.Invoke(); }
        if (serviceType == typeof(SynapseCompiler)) { return inner.GetService(serviceType) ?? compiler?.Invoke(); }
        if (serviceType == typeof(ISynapseHost) || serviceType == typeof(UnitDeployer)) { return inner.GetService(serviceType) ?? host?.Invoke(); }
        if (serviceType == typeof(ConfirmationPolicies)) { return inner.GetService(serviceType) ?? confirmationPolicies?.Invoke(); }
        if (CapabilityFakes.IsContract(serviceType)) { return fakes.Resolve(serviceType); }
        return CapabilityFakes.ListedContract(serviceType) is { } contract ? fakes.All(contract) : inner.GetService(serviceType);
    }

    public Task<TCapability> Resolve<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
        => Task.FromResult(fakes.Resolve<TCapability>());

    public Task<IReadOnlyList<CapabilityConnection<TCapability>>> ResolveAll<TCapability>(BrainId brain, CancellationToken ct) where TCapability : class
        => Task.FromResult<IReadOnlyList<CapabilityConnection<TCapability>>>(
            [.. fakes.Names<TCapability>().Select(name => new CapabilityConnection<TCapability>(name, name, fakes.Resolve<TCapability>(name)))]);
}
