using System.Reflection;
using DigitalBrain.Capabilities;
using DigitalBrain.Components;
using DigitalBrain.Limits;

namespace DigitalBrain.Modules;

public sealed record ModuleAuth(string Scheme, IReadOnlyList<string> Scopes);

public sealed record ModuleManifest(
    IReadOnlyList<CapabilityId> Provides,
    IReadOnlyList<CapabilityId> Requires,
    IReadOnlyList<Need> Needs,
    IReadOnlyList<Setting> Settings,
    IReadOnlyList<Secret> Secrets)
{
    public string? Id { get; init; }

    public IReadOnlyList<PrivilegedGrant> Privileged { get; init; } = [];

    public ModuleAuth? Auth { get; init; }

    public IReadOnlyList<ActionDescriptor> Actions { get; init; } = [];

    public static ModuleManifest From(ComponentManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var rawId = manifest.Id.Value;
        var id = string.IsNullOrWhiteSpace(rawId)
            ? null
            : rawId.StartsWith("module.", StringComparison.Ordinal)
                ? rawId["module.".Length..]
                : rawId;
        var provides = manifest.Provides
            .Select(static type => type.GetCustomAttribute<CapabilityAttribute>(inherit: false)?.Id)
            .OfType<CapabilityId>()
            .Distinct()
            .ToArray();
        return new ModuleManifest(provides, [], [], [], []) { Id = id };
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Module classes and their public static Manifest properties are preserved by AotPreservationGenerator.")]
    public static ModuleManifest Of(Type moduleType)
    {
        ArgumentNullException.ThrowIfNull(moduleType);
        if (!typeof(Module).IsAssignableFrom(moduleType))
        {
            throw new InvalidOperationException($"{moduleType.FullName} does not derive from {typeof(Module).FullName}.");
        }
        var attribute = moduleType.GetCustomAttribute<ModuleAttribute>(inherit: false)
            ?? throw new InvalidOperationException($"{moduleType.FullName} has no [Module(id)] attribute.");
        var property = moduleType.GetProperty("Manifest", BindingFlags.Public | BindingFlags.Static);
        if (property is null || property.PropertyType != typeof(ModuleManifest)
            || property.GetValue(null) is not ModuleManifest manifest)
        {
            throw new InvalidOperationException($"{moduleType.FullName} has no public static ModuleManifest Manifest property.");
        }
        RejectDuplicates(manifest.Provides, $"Module '{attribute.Id}' ({moduleType.FullName}) Provides");
        RejectDuplicates(manifest.Requires, $"Module '{attribute.Id}' ({moduleType.FullName}) Requires");
        return manifest with { Id = attribute.Id };
    }

    internal static IReadOnlyList<CapabilityId> RejectDuplicates(IReadOnlyList<CapabilityId> ids, string where)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var seen = new HashSet<CapabilityId>();
        foreach (var id in ids)
        {
            if (!seen.Add(id)) { throw new InvalidDataException($"{where} lists capability {id} more than once."); }
        }
        return ids;
    }
}
