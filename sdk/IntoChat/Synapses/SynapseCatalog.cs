using System.Reflection;

namespace IntoChat.Units;

public sealed class SynapseCatalog
{
    public static SynapseCatalog Empty { get; } = new(new Dictionary<string, Type>(StringComparer.Ordinal), []);

    private SynapseCatalog(IReadOnlyDictionary<string, Type> states, IReadOnlyList<SynapseDescriptor> synapses)
    {
        States = states;
        Synapses = synapses;
    }

    public IReadOnlyDictionary<string, Type> States { get; }

    public IReadOnlyList<SynapseDescriptor> Synapses { get; }

    public static SynapseCatalog From(IReadOnlyDictionary<string, Type> states, IReadOnlyList<SynapseDescriptor> synapses)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(synapses);
        return new SynapseCatalog(
            new Dictionary<string, Type>(states, StringComparer.Ordinal),
            [.. synapses]);
    }

    public static SynapseCatalog Scan(params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        return Empty;
    }

    internal static SynapseCatalog Scan(IEnumerable<Type> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        return Empty;
    }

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
        var schedules = own.Where(d => d.Every is not null).Select(d => d.Every!).Distinct(StringComparer.Ordinal).ToList();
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

    private static SynapseShapeException Duplicate(string alias, Type first, Type second) =>
        new($"State alias '{alias}' is declared by both {first.FullName} and {second.FullName}.");
}
