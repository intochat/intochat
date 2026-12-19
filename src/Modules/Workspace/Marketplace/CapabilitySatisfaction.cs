using System.Reflection;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.Entities;
using IntoChat.OS.Runtime;

namespace IntoChat.OS.Modules.Apps;

internal enum EntityAdapterBindingKind
{
    Mcp = 0,
    Connector = 1,
    Cli = 2,
    Builtin = 3,
}

internal sealed record EntityAdapterMatch(string EntityId, EntityAdapterBindingKind Kind, string AdapterId, string? NeuronKey);

internal sealed class ConnectedModuleSatisfaction(INeuronProxies brains, IServiceProvider? services = null) : ICapabilitySatisfaction
{
    private static readonly Type[] KnownEntityContractTypes =
    [
        typeof(IDocumentationEntity),
        typeof(ISourceControlEntity),
        typeof(IRasterCanvasEntity),
    ];

    private static readonly IReadOnlyDictionary<string, Func<ConnectionSummary, bool>> EntityPredicates =
        new Dictionary<string, Func<ConnectionSummary, bool>>(StringComparer.Ordinal)
        {
            ["entity.docs.official"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.docs.official") || AppCapabilities.Satisfies(c.Provides, "docs") || AppCapabilities.Satisfies(c.Provides, "web")
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("learn", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("doc", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("context7", StringComparison.OrdinalIgnoreCase))),
            ["entity.vcs"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.vcs")
                || string.Equals(c.Kind, "github", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Kind, "gitlab", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Kind, "git", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("github", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("git", StringComparison.OrdinalIgnoreCase))),
            ["entity.canvas.raster"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.canvas.raster")
                || string.Equals(c.Kind, "artcraft", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Kind, "photocraft", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("photocraft", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("artcraft", StringComparison.OrdinalIgnoreCase))),
        };

    public async Task<bool> Satisfied(string brain, string capability, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);
        var connections = await brains.Get<IConnectionRequests>(IConnectionRequests.Key(brain)).ListConnections().WaitAsync(ct).ConfigureAwait(false);
        if (Satisfies(connections, capability)) { return true; }
        return IsEntityContract(capability) && ResolveEntityAdapters(connections, capability, services).Count > 0;
    }

    public static bool Satisfies(IEnumerable<ConnectionSummary> connections, string capability)
    {
        ArgumentNullException.ThrowIfNull(connections);
        if (string.IsNullOrWhiteSpace(capability)) { return false; }
        var normalized = capability.Trim();
        var isEntity = IsEntityContract(normalized);
        foreach (var connection in connections)
        {
            if (!string.Equals(connection.Status, "connected", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (AppCapabilities.Satisfies(connection.Provides, normalized) || (isEntity && MatchesEntityConnection(connection, normalized))) { return true; }
        }
        return false;
    }

    internal static IReadOnlyList<EntityAdapterMatch> ResolveEntityAdapters(
        IEnumerable<ConnectionSummary> connections, string entityId, IServiceProvider? services = null)
    {
        var matches = new List<EntityAdapterMatch>();
        var normalized = entityId.Trim();
        foreach (var c in connections.Where(static c => string.Equals(c.Status, "connected", StringComparison.OrdinalIgnoreCase)).OrderBy(static c => c.Order))
        {
            if (!MatchesEntityConnection(c, normalized) && !AppCapabilities.Satisfies(c.Provides, normalized)) { continue; }
            var kind = string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase) ? EntityAdapterBindingKind.Mcp : EntityAdapterBindingKind.Connector;
            matches.Add(new(normalized, kind, $"{c.Kind}:{c.Id}", c.Neuron));
        }
        AddBuiltinAdapters(services, normalized, matches);
        return matches;
    }

    internal static string[] DiscoverEntityContracts(params Assembly[] assemblies)
        => [.. KnownEntityContractTypes
            .Where(t => assemblies.Length == 0 || assemblies.Contains(t.Assembly))
            .Select(static t => t.GetCustomAttribute<EntityContractAttribute>(inherit: false)?.EntityId)
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Cast<string>()
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static id => id, StringComparer.Ordinal)];

    private static void AddBuiltinAdapters(IServiceProvider? services, string normalized, List<EntityAdapterMatch> matches)
    {
        if (services is null) { return; }
        if (string.Equals(normalized, "entity.vcs", StringComparison.Ordinal) && services.GetService(typeof(ICompartmentSlotPool)) is not null)
        { matches.Add(new(normalized, EntityAdapterBindingKind.Cli, "gh-cli-slot", null)); }
        else if (string.Equals(normalized, "entity.docs.official", StringComparison.Ordinal))
        { matches.Add(new(normalized, EntityAdapterBindingKind.Builtin, "offline-docs-cache", null)); }
        else if (string.Equals(normalized, "entity.canvas.raster", StringComparison.Ordinal))
        { matches.Add(new(normalized, EntityAdapterBindingKind.Builtin, "photocraft-studio", null)); }
    }

    private static bool IsEntityContract(string capability) => capability.StartsWith("entity.", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesEntityConnection(ConnectionSummary connection, string entityId)
    {
        if (EntityPredicates.TryGetValue(entityId, out var predicate)) { return predicate(connection); }
        var suffix = entityId["entity.".Length..];
        return connection.Id.Contains(suffix, StringComparison.OrdinalIgnoreCase)
            || connection.Kind.Contains(suffix, StringComparison.OrdinalIgnoreCase)
            || AppCapabilities.Satisfies(connection.Provides, suffix);
    }
}
