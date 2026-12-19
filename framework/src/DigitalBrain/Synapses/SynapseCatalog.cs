using System.Reflection;

namespace DigitalBrain.Units;

public sealed class SynapseCatalog
{
    private const BindingFlags AllMethods = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;

    private SynapseCatalog(IReadOnlyDictionary<string, Type> states, IReadOnlyList<SynapseDescriptor> synapses)
    {
        States = states;
        Synapses = synapses;
    }

    public IReadOnlyDictionary<string, Type> States { get; }

    public IReadOnlyList<SynapseDescriptor> Synapses { get; }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Synapse state records and [Synapse] methods are preserved at compile time by AotPreservationGenerator.")]
    public static SynapseCatalog Scan(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        return Build(assemblies.SelectMany(a => a.GetTypes()), strictStates: false);
    }

    internal static SynapseCatalog Scan(IEnumerable<Type> candidates) => Build(candidates, strictStates: true);

    public IReadOnlyList<SynapseDescriptor> For(string stateAlias) =>
        [.. Synapses.Where(d => string.Equals(d.StateAlias, stateAlias, StringComparison.Ordinal))];

    public SynapseNeeds NeedsOf(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        if (!States.ContainsKey(alias))
        {
            throw new SynapseShapeException($"No state '{alias}' in this catalog.");
        }

        var own = For(alias);
        var schedules = own.Where(d => d.Every is not null).Select(d => d.Every!).DistinctBy(s => s.Text, StringComparer.Ordinal).ToList();
        var reactions = own.Where(d => d.Kind == SynapseKind.Reaction)
            .Select(d => d.SignalAlias is { } signal ? SynapseNeeds.AliasPrefix + signal : d.Function.Name)
            .ToList();
        return new SynapseNeeds(alias, schedules, reactions, own.Any(d => d.Kind == SynapseKind.View));
    }

    public SynapseCatalog Merge(SynapseCatalog other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var states = new Dictionary<string, Type>(States, StringComparer.Ordinal);
        foreach (var (alias, type) in other.States)
        {
            if (!states.TryAdd(alias, type))
            {
                throw Duplicate(alias, states[alias], type);
            }
        }

        return new SynapseCatalog(states, [.. Synapses, .. other.Synapses]);
    }

    public SynapseCatalog Without(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);
        var states = new Dictionary<string, Type>(States, StringComparer.Ordinal);
        states.Remove(alias);
        return new SynapseCatalog(states, [.. Synapses.Where(d => !string.Equals(d.StateAlias, alias, StringComparison.Ordinal))]);
    }

    public SynapseCatalog Replace(SynapseCatalog other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var kept = this;
        foreach (var alias in other.States.Keys)
        {
            kept = kept.Without(alias);
        }

        return kept.Merge(other);
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Synapse state records and [Synapse] methods are preserved at compile time by AotPreservationGenerator.")]
    private static SynapseCatalog Build(IEnumerable<Type> types, bool strictStates)
    {
        var all = types.ToList();
        var states = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in all)
        {
            if (type.GetCustomAttribute<StateAttribute>() is { } state && !states.TryAdd(state.Alias, type))
            {
                throw Duplicate(state.Alias, states[state.Alias], type);
            }
        }

        var methods = all
            .SelectMany(t => t.GetMethods(AllMethods).Where(m => m.IsDefined(typeof(SynapseAttribute), false)).OrderBy(m => m.MetadataToken))
            .ToList();

        var used = methods.Select(m => m.GetCustomAttribute<SynapseAttribute>()!.State).ToHashSet(StringComparer.Ordinal);
        foreach (var (alias, type) in states)
        {
            if ((strictStates || used.Contains(alias)) && !CreatableEmpty(type))
            {
                throw new SynapseShapeException($"{type.FullName}: state record '{alias}' needs a public parameterless constructor (optional constructor parameters do not count).");
            }
        }

        var synapses = methods.Select(m => SynapseShape.Of(m, states)).ToList();
        return new SynapseCatalog(states, synapses);
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Synapse state records and their parameterless constructors are preserved by AotPreservationGenerator.")]
    private static bool CreatableEmpty(Type type) =>
        type.GetConstructor(Type.EmptyTypes) is not null;

    private static SynapseShapeException Duplicate(string alias, Type first, Type second) =>
        new($"State alias '{alias}' is declared by both {first.FullName} and {second.FullName}.");
}
