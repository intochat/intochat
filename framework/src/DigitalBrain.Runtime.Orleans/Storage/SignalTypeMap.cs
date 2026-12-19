using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using DigitalBrain.Limits;
using DigitalBrain.Units;

namespace DigitalBrain.Runtime.Orleans;

internal sealed class SignalTypeMap
{
    private static readonly Type[] BuiltInSignals =
    [
        typeof(Gap),
        typeof(DigitalBrain.Rules.Rejected),
        typeof(StateChanged),
        typeof(SynapseFailed),
        typeof(Installed),
        typeof(Retired),
        typeof(InstallRequested),
        typeof(InstallDenied),
        typeof(Deployed),
        typeof(Staged),
        typeof(Undeployed),
        typeof(StageChanged),
        typeof(StageDropped),
        typeof(AliasesClaimed),
        typeof(AliasesReleased),
        typeof(DigitalBrain.Confirmation.ConfirmationRequested),
        typeof(DigitalBrain.Confirmation.ConfirmationResolved),
        typeof(PolicyProposed),
        typeof(PolicyAdopted),
        typeof(PolicyRefused),
        typeof(PolicyRetired),
        typeof(DigitalBrain.Time.Tick),
        typeof(DigitalBrain.Time.Registered),
        typeof(DigitalBrain.Time.Unregistered),
        typeof(Asked),
        typeof(Answered),
        typeof(ViewChanged),
        typeof(BuildRefused),
    ];

    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, Type> byAlias = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Type, string> byType = new();

    public SignalTypeMap(IEnumerable<Assembly> assemblies) : this(assemblies, []) { }

    internal SignalTypeMap(IEnumerable<Assembly> assemblies, IEnumerable<Type> selectedModules)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        ArgumentNullException.ThrowIfNull(selectedModules);
        foreach (var builtIn in BuiltInSignals) { Add(builtIn); }
        foreach (var type in Hosting.NeuronTypeRegistry.SelectedLoadable(assemblies.Distinct(), selectedModules))
        {
            if (type.IsAbstract || !typeof(Signal).IsAssignableFrom(type) || type.GetCustomAttribute<SignalAttribute>() is null) { continue; }
            Add(type);
        }
    }

    public IReadOnlyCollection<string> Aliases => [.. byAlias.Keys];
    public bool TryResolve(string alias, out Type type) => byAlias.TryGetValue(alias, out type!);
    public bool TryAliasOf(Type type, out string alias) => byType.TryGetValue(type, out alias!);

    public void Register(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        lock (gate) { Add(type); }
    }

    public void Replace(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        lock (gate)
        {
            var alias = AliasOf(type);
            if (byAlias.TryGetValue(alias, out var existing)) { _ = byType.TryRemove(existing, out _); }
            byAlias[alias] = type;
            byType[type] = alias;
        }
    }

    public void Unregister(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        lock (gate)
        {
            if (byAlias.TryRemove(alias, out var type)) { _ = byType.TryRemove(type, out _); }
        }
    }

    private static string AliasOf(Type type)
        => type.GetCustomAttribute<SignalAttribute>()?.Alias ?? throw new InvalidOperationException($"{type.FullName} has no SignalAttribute.");

    private void Add(Type type)
    {
        var alias = AliasOf(type);
        if (byAlias.TryGetValue(alias, out var existing))
        {
            if (existing == type) { return; }
            throw new InvalidOperationException($"Signal alias '{alias}' is declared by both {existing.FullName} and {type.FullName}.");
        }
        byAlias[alias] = type;
        byType[type] = alias;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "[Signal] records are preserved at compile time by AotPreservationGenerator.")]
    private static IEnumerable<Type> Loadable(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException error) { return error.Types.OfType<Type>(); }
    }
}

internal sealed record SignalAssemblies(Assembly[] Assemblies);
