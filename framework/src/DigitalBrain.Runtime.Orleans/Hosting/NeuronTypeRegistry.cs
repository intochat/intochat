using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Scheduling;
using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Orleans.Hosting;

internal enum HostPolicy
{
    Affine,
    Reentrant,
    Stateless,
    Durable,
}

internal sealed record NeuronRegistration(string Type, Type Class, string StateName, HostPolicy Policy, IReadOnlyList<Type> Contracts);

internal sealed class NeuronTypeRegistry : DigitalBrain.Components.IHostedNeuronTypes
{
    internal const string AffineGrainType = "neuron.host";
    internal const string ReentrantGrainType = "neuron.host.reentrant";
    internal const string StatelessGrainType = "neuron.host.stateless";
    internal const string DurableGrainType = "neuron.host.durable";
    internal const string DefaultStateName = "state";

    private readonly ConcurrentDictionary<string, NeuronRegistration> _types = new(StringComparer.Ordinal);

    public NeuronTypeRegistry(IEnumerable<Assembly> assemblies) : this(assemblies, []) { }

    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "Synapse state records and UnitNeuron<TState> are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic synapse units execute inside JIT Sandbox or collectible contexts.")]
    internal NeuronTypeRegistry(IEnumerable<Assembly> assemblies, IEnumerable<Type> selectedModules)
        : this(ModuleTypeScoping.SelectedLoadable(Listed(assemblies), selectedModules).Concat(BuiltInNeurons()))
    {
        var listed = Listed(assemblies);
        Catalog = SynapseCatalog.Scan(listed);
        Actions = ModuleTypeScoping.ScanActions(listed, selectedModules);
        foreach (var (alias, record) in Catalog.States)
        {
            var neuronClass = typeof(UnitNeuron<>).MakeGenericType(record);
            if (_types.TryGetValue(alias, out var other))
            {
                throw new InvalidOperationException($"Neuron type '{alias}' is claimed by {other.Class.FullName} and the [State] record {record.FullName}.");
            }
            _types[alias] = new NeuronRegistration(alias, neuronClass, DefaultStateName, HostPolicy.Affine, []);
        }
    }

    internal NeuronTypeRegistry(IEnumerable<Type> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        foreach (var type in candidates.Distinct())
        {
            if (!type.IsClass || type.GetCustomAttribute<NeuronAttribute>(inherit: false) is not { } neuron) { continue; }
            if (type.IsAbstract || type.IsGenericTypeDefinition || !typeof(Neuron).IsAssignableFrom(type)) { continue; }
            if (_types.TryGetValue(neuron.Type, out var other) && other.Class != type)
            {
                throw new InvalidOperationException($"Neuron type '{neuron.Type}' is claimed by {other.Class.FullName} and {type.FullName}.");
            }
            _ = CallPolicy.PredicateOf(type);
            _types[neuron.Type] = new NeuronRegistration(neuron.Type, type, neuron.State ?? DefaultStateName, PolicyOf(type), ContractsOf(type));
        }
    }

    public SynapseCatalog Catalog { get; } = SynapseCatalog.Scan();
    public IReadOnlyList<ActionDescriptor> Actions { get; } = [];
    public IReadOnlyCollection<string> Names => [.. _types.Keys];
    public IReadOnlyCollection<NeuronRegistration> Registrations => [.. _types.Values];

    public bool IsHosted(string neuronType) => !string.IsNullOrWhiteSpace(neuronType) && _types.ContainsKey(neuronType);
    public bool IsContractHosted(Type contract) => contract is not null && _types.Values.Any(r => r.Contracts.Contains(contract) || contract.IsAssignableFrom(r.Class));
    public bool TryGetNeuronClass(string neuronType, out Type? neuronClass) => TryGet(neuronType, out neuronClass);

    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "Synapse state records and UnitNeuron<TState> are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic synapse units execute inside JIT Sandbox or collectible contexts.")]
    public static NeuronRegistration StateRegistration(string alias, Type stateRecord)
        => new(alias, typeof(UnitNeuron<>).MakeGenericType(stateRecord), DefaultStateName, HostPolicy.Affine, []);

    public bool TryGet(string type, [NotNullWhen(true)] out Type? neuronClass)
    {
        neuronClass = _types.TryGetValue(type, out var registration) ? registration.Class : null;
        return neuronClass is not null;
    }

    public bool TryGetRegistration(string type, [NotNullWhen(true)] out NeuronRegistration? registration) => _types.TryGetValue(type, out registration);

    public NeuronRegistration Require(string type)
        => _types.TryGetValue(type, out var registration) ? registration
            : throw new Invocation.BindingException($"No neuron class is hosted for type '{type}'.");

    public static HostPolicy PolicyOf(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        if (neuronClass.IsDefined(typeof(StatelessNeuronAttribute), inherit: false)) { return HostPolicy.Stateless; }
        if (neuronClass.IsDefined(typeof(DurableNeuronAttribute), inherit: true)) { return HostPolicy.Durable; }
        return neuronClass.IsDefined(typeof(ReentrantAttribute), inherit: true) ? HostPolicy.Reentrant : HostPolicy.Affine;
    }

    public static string GrainTypeOf(HostPolicy policy) => policy switch
    {
        HostPolicy.Reentrant => ReentrantGrainType,
        HostPolicy.Stateless => StatelessGrainType,
        HostPolicy.Durable => DurableGrainType,
        _ => AffineGrainType,
    };

    private static Type[] BuiltInNeurons()
        => [typeof(InstallsNeuron), typeof(OffersNeuron), typeof(SourcesNeuron), typeof(PoliciesNeuron), typeof(TimeNeuron), typeof(DigitalBrain.Operations.OperationNeuron), typeof(DigitalBrain.Confirmation.ConfirmationsNeuron), typeof(UnitDeployment)];

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron classes and contract interfaces are preserved at compile time by AotPreservationGenerator.")]
    private static Type[] ContractsOf(Type neuronClass)
        => [.. neuronClass.GetInterfaces().Where(face => face.Assembly != typeof(Neuron).Assembly && face.Assembly != typeof(object).Assembly)];

    private static Assembly[] Listed(IEnumerable<Assembly> assemblies)
        => [.. (assemblies ?? throw new ArgumentNullException(nameof(assemblies))).Distinct()];

    internal static IEnumerable<Type> SelectedLoadable(IEnumerable<Assembly> assemblies, IEnumerable<Type> selectedModules)
        => ModuleTypeScoping.SelectedLoadable(assemblies, selectedModules);
}
