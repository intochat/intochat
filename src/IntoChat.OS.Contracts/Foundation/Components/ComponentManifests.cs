using System.Collections.Concurrent;

namespace DigitalBrain.Components;

public enum ComponentKind
{
    Module,
    App,
    Unit,
    Agent,
}

public sealed record ComponentFace(
    string Title,
    string Description = "",
    string? Icon = null,
    string? Category = null,
    int? Dock = null,
    bool Maximized = false);

public sealed record OperationSpec(
    string Name,
    string Description = "",
    Type? Input = null,
    string? ParametersJson = null,
    string? SignalAlias = null);

public sealed record ComponentManifest(
    ComponentId Id,
    ComponentFace? Face = null,
    OperationSpec[]? Operations = null,
    ComponentKind Kind = ComponentKind.App,
    string Version = "1.0",
    Type[]? Provides = null,
    Type[]? Emits = null,
    Type[]? Reacts = null)
{
    public OperationSpec[] Operations { get; init; } = Operations ?? [];

    public Type[] Provides { get; init; } = Provides ?? [];

    public Type[] Emits { get; init; } = Emits ?? [];

    public Type[] Reacts { get; init; } = Reacts ?? [];

    internal ComponentManifest Merge(ComponentManifest additional)
    {
        var mergedFace = Face ?? additional.Face;
        var mergedOps = MergeOperations(additional.Operations);
        var mergedKind = Kind == ComponentKind.Module || additional.Kind == ComponentKind.Module
            ? ComponentKind.Module
            : (Kind == ComponentKind.App && additional.Kind != ComponentKind.App ? additional.Kind : Kind);
        var mergedVersion = (string.IsNullOrWhiteSpace(Version) || string.Equals(Version, "1.0", StringComparison.Ordinal))
            && !string.IsNullOrWhiteSpace(additional.Version)
            && !string.Equals(additional.Version, "1.0", StringComparison.Ordinal)
            ? additional.Version
            : Version;
        var mergedProvides = MergeTypes(Provides, additional.Provides);
        var mergedEmits = MergeTypes(Emits, additional.Emits);
        var mergedReacts = MergeTypes(Reacts, additional.Reacts);
        return this with
        {
            Face = mergedFace,
            Operations = mergedOps,
            Kind = mergedKind,
            Version = mergedVersion,
            Provides = mergedProvides,
            Emits = mergedEmits,
            Reacts = mergedReacts,
        };
    }

    private OperationSpec[] MergeOperations(OperationSpec[] additional)
    {
        if (additional.Length == 0) { return Operations; }
        if (Operations.Length == 0) { return additional; }
        var seen = new HashSet<string>(Operations.Select(static o => o.Name), StringComparer.Ordinal);
        var merged = new List<OperationSpec>(Operations);
        foreach (var op in additional)
        {
            if (seen.Add(op.Name)) { merged.Add(op); }
        }
        return [.. merged];
    }

    private static Type[] MergeTypes(Type[] existing, Type[] additional)
    {
        if (additional.Length == 0) { return existing; }
        if (existing.Length == 0) { return additional; }
        var seen = new HashSet<Type>(existing);
        var merged = new List<Type>(existing);
        foreach (var type in additional)
        {
            if (seen.Add(type)) { merged.Add(type); }
        }
        return [.. merged];
    }
}

public static class ComponentManifests
{
    private static readonly ConcurrentDictionary<ComponentId, ComponentManifest> ByComponent = new();
    private static readonly ConcurrentDictionary<Type, Type[]> ReactsByNeuronClass = new();

    public static void Register(ComponentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.Id.Value, nameof(manifest));
        ByComponent.AddOrUpdate(manifest.Id, manifest, (_, existing) => existing.Merge(manifest));
    }

    public static void Register(Type neuronClass, ComponentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        Register(manifest);
        if (manifest.Reacts.Length > 0)
        {
            ReactsByNeuronClass[neuronClass] = manifest.Reacts;
        }
    }

    public static ComponentManifest? Of(ComponentId id)
        => ByComponent.TryGetValue(id, out var manifest) ? manifest : null;

    public static ComponentManifest? Of(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return ComponentRegistry.Of(neuronClass) is { } component ? Of(component) : null;
    }

    public static IReadOnlyCollection<ComponentManifest> All => [.. ByComponent.Values];

    public static Type[] ReactsOf(Type neuronClass)
    {
        ArgumentNullException.ThrowIfNull(neuronClass);
        return ReactsByNeuronClass.TryGetValue(neuronClass, out var reacts) ? reacts : [];
    }
}
