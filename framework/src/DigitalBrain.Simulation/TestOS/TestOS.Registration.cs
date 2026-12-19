using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Kernel;
using DigitalBrain.Limits;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using DigitalBrain.Units;

namespace DigitalBrain.Testing;

public sealed partial class TestOS
{
    public TestOS Register<TNeuron>() where TNeuron : Neuron => Register(typeof(TNeuron));

    public TestOS Register<TNeuron>(string neuronType) where TNeuron : Neuron
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(neuronType);
        return RegisterExplicit(neuronType.Trim(), typeof(TNeuron));
    }

    public TestOS Register(Assembly assembly) => Register(assembly, []);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS assembly registration runs over AotPreservationGenerator-rooted assemblies or JIT simulation.")]
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "TestOS state records and neuron classes are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "TestOS state records and UnitNeuron<T> are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    public TestOS Register(Assembly assembly, IEnumerable<Type> selectedModules)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentNullException.ThrowIfNull(selectedModules);
        ScanModuleActions(assembly);
        var scanned = IsCacheable(assembly)
            ? AssemblyCatalogs.GetOrAdd(assembly, static a => SynapseCatalog.Scan(a))
            : SynapseCatalog.Scan(assembly);
        Source.Merge(scanned);
        RegisterScannedStates(assembly, scanned);
        foreach (var type in FilterBySelectedModules(assembly, selectedModules)) { Register(type); }
        return this;
    }

    public TestOS Unregister(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        Source.Remove(alias);
        if (_types.TryGetValue(alias, out var type) && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(UnitNeuron<>))
        {
            _ = _types.TryRemove(new KeyValuePair<string, Type>(alias, type));
            foreach (var host in _hosts.Values.Where(host => host.Id.Type == alias).ToList())
            {
                if (_hosts.TryRemove(new KeyValuePair<NeuronId, TestNeuronHost>(host.Id, host)))
                {
                    Delivery.RemoveSubscriber(host.Id);
                    host.Dispose();
                }
            }
        }
        return this;
    }

    internal Type? ClassOf(string neuronType) => _types.TryGetValue(neuronType, out var type) ? type : null;

    internal bool IsContractHosted(Type contract) => contract is not null && _types.Values.Any(contract.IsAssignableFrom);

    internal Type? TypeOf(string alias)
    {
        if (_signalTypes.TryGetValue(alias, out var type)) { return type; }
        return FindStaticSignalType(alias) ?? ScanLoadedSignalType(alias) ?? FindLiveCatalogSignalType(alias);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS state records and neuron classes are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("Trimming", "IL2071", Justification = "TestOS state records and UnitNeuron<T> are preserved by AotPreservationGenerator.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Dynamic UnitNeuron<T> instantiation is used in JIT simulation.")]
    private void RegisterScannedStates(Assembly assembly, SynapseCatalog scanned)
    {
        foreach (var (alias, record) in scanned.States)
        {
            if (record.IsAbstract || record.GetConstructor(Type.EmptyTypes) is null) { continue; }
            var neuron = typeof(UnitNeuron<>).MakeGenericType(record);
            var registered = _types.GetOrAdd(alias, neuron);
            if (registered != neuron) { throw new ArgumentException($"State alias '{alias}' is already registered for {registered.FullName}.", nameof(assembly)); }
        }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS assembly registration runs over AotPreservationGenerator-rooted assemblies or JIT simulation.")]
    private static IEnumerable<Type> FilterBySelectedModules(Assembly assembly, IEnumerable<Type> selectedModules)
    {
        var neuronTypes = IsCacheable(assembly)
            ? AssemblyNeuronTypes.GetOrAdd(assembly, static a => [.. a.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(Neuron).IsAssignableFrom(type) && type.IsDefined(typeof(NeuronAttribute), false))])
            : assembly.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(Neuron).IsAssignableFrom(type) && type.IsDefined(typeof(NeuronAttribute), false));

        var selected = selectedModules.Where(m => m.Assembly == assembly).ToHashSet();
        if (selected.Count == 0) { return neuronTypes; }

        var declaredModules = assembly.GetTypes()
            .Where(static t => t is { IsClass: true, IsAbstract: false } && typeof(Modules.Module).IsAssignableFrom(t) && t.IsDefined(typeof(ModuleAttribute), inherit: false))
            .ToArray();
        if (!HasDisjointModuleNamespaces(declaredModules)) { return neuronTypes; }
        return neuronTypes.Where(t => { var owners = OwningModules(t, declaredModules); return owners.Count == 0 || owners.Any(selected.Contains); });
    }

    private static bool HasDisjointModuleNamespaces(Type[] declaredModules)
    {
        var namespaces = declaredModules.Select(static m => m.Namespace).Where(static ns => !string.IsNullOrEmpty(ns)).Distinct(StringComparer.Ordinal).ToArray();
        if (namespaces.Length <= 1) { return false; }
        for (var i = 0; i < namespaces.Length; i++)
        {
            var a = namespaces[i]!;
            for (var j = 0; j < namespaces.Length; j++)
            {
                if (i == j) { continue; }
                var b = namespaces[j]!;
                if (b.Length > a.Length && b[a.Length] == '.' && b.StartsWith(a, StringComparison.Ordinal)) { return false; }
            }
        }
        return true;
    }

    private static List<Type> OwningModules(Type type, Type[] declaredModules)
    {
        if (declaredModules.Length <= 1 || string.IsNullOrEmpty(type.Namespace)) { return []; }
        var ns = type.Namespace;
        var bestLength = -1;
        var best = new List<Type>();
        foreach (var module in declaredModules)
        {
            var modNs = module.Namespace;
            if (string.IsNullOrEmpty(modNs)) { continue; }
            if (!string.Equals(ns, modNs, StringComparison.Ordinal) && !(ns.Length > modNs.Length && ns[modNs.Length] == '.' && ns.StartsWith(modNs, StringComparison.Ordinal))) { continue; }
            if (modNs.Length > bestLength) { bestLength = modNs.Length; best.Clear(); best.Add(module); }
            else if (modNs.Length == bestLength) { best.Add(module); }
        }
        return best;
    }

    private TestOS Register(Type type)
    {
        if (!typeof(Neuron).IsAssignableFrom(type) || type.IsAbstract) { throw new ArgumentException($"{type.FullName} is not a concrete neuron class.", nameof(type)); }
        var name = type.GetCustomAttribute<NeuronAttribute>(false)?.Type ?? throw new ArgumentException($"{type.FullName} has no [Neuron(\"type\")] attribute.", nameof(type));
        return RegisterExplicit(name, type);
    }

    private TestOS RegisterExplicit(string name, Type type)
    {
        if (!typeof(Neuron).IsAssignableFrom(type) || type.IsAbstract) { throw new ArgumentException($"{type.FullName} is not a concrete neuron class.", nameof(type)); }
        var registered = _types.GetOrAdd(name, type);
        if (registered != type) { throw new ArgumentException($"Neuron type '{name}' is already registered for {registered.FullName}.", nameof(type)); }
        DeclarativeReacts.Register(name, type);
        _ = CallMarkers.Predicate(type);
        if (type.Assembly != typeof(Neuron).Assembly) { ScanModuleActions(type.Assembly); }
        return this;
    }

    private void ScanModuleActions(Assembly assembly)
    {
        if (!_scannedModules.TryAdd(assembly, 0)) { return; }
        var actions = IsCacheable(assembly) ? AssemblyModuleActions.GetOrAdd(assembly, static a => LoadModuleActions(a)) : LoadModuleActions(assembly);
        foreach (var action in actions) { _ = _actions.TryAdd(action.Name, action); }
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Module classes are preserved by AotPreservationGenerator.")]
    private static ActionDescriptor[] LoadModuleActions(Assembly assembly)
    {
        var actions = new List<ActionDescriptor>();
        foreach (var moduleType in assembly.GetTypes().Where(static type => type is { IsAbstract: false, IsClass: true } && typeof(Modules.Module).IsAssignableFrom(type) && type.IsDefined(typeof(ModuleAttribute), false)))
        {
            try { actions.AddRange(ModuleManifest.Of(moduleType).Actions); }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException) { _ = error; }
        }
        return [.. actions];
    }

    private Type? FindStaticSignalType(string alias)
    {
        foreach (var desc in Source.Static.Synapses)
        {
            if (desc.Signal is { } signalType && SignalAliases.Of(signalType) == alias)
            {
                _signalTypes[alias] = signalType;
                return signalType;
            }
        }
        if (StaticSignalTypes.TryGetValue(alias, out var cachedSignal))
        {
            _signalTypes[alias] = cachedSignal;
            return cachedSignal;
        }
        return null;
    }

    private Type? ScanLoadedSignalType(string alias)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.IsCollectible) { continue; }
            foreach (var t in Loadable(assembly))
            {
                if (typeof(Signal).IsAssignableFrom(t) && !t.IsAbstract && SignalAliases.Of(t) == alias)
                {
                    if (!t.IsCollectible) { _signalTypes[alias] = t; StaticSignalTypes.TryAdd(alias, t); }
                    return t;
                }
            }
        }
        return null;
    }

    private Type? FindLiveCatalogSignalType(string alias)
        => Source.Static.Synapses
            .Concat(_liveCatalogs.Values.SelectMany(c => c.Synapses))
            .Select(d => d.Signal)
            .FirstOrDefault(signalType => signalType is not null && SignalAliases.Of(signalType) == alias);

    private static bool IsCacheable(Assembly assembly) => !assembly.IsDynamic && !assembly.IsCollectible;

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TestOS assembly types are preserved by AotPreservationGenerator.")]
    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }
}
