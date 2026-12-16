using System.Reflection;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Runtime;

namespace IntoChat.OS.Modules.Apps;

internal enum EntityAdapterBindingKind
{
    Mcp = 0,
    Connector = 1,
    Cli = 2,
    Builtin = 3,
}

internal sealed record EntityAdapterMatch(
    string EntityId,
    EntityAdapterBindingKind Kind,
    string AdapterId,
    string? NeuronKey);

// A connected connection whose module provides the capability (ConnectionSummary.Provides, read from the module's
// ModuleManifest, 05-07) OR satisfies a universal [EntityContract("entity.*")] via interchangeable MCP/CLI/Connector
// adapters; a pending, expired or failing connection satisfies nothing (D-10).
internal sealed class ConnectedModuleSatisfaction(
    INeuronProxies brains,
    IServiceProvider? services = null) : ICapabilitySatisfaction
{
    private static readonly IReadOnlyDictionary<string, Func<ConnectionSummary, bool>> EntityPredicates =
        new Dictionary<string, Func<ConnectionSummary, bool>>(StringComparer.Ordinal)
        {
            ["entity.docs.official"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.docs.official")
                || AppCapabilities.Satisfies(c.Provides, "docs")
                || AppCapabilities.Satisfies(c.Provides, "web")
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("learn", StringComparison.OrdinalIgnoreCase)
                        || c.Id.Contains("doc", StringComparison.OrdinalIgnoreCase)
                        || c.Id.Contains("context7", StringComparison.OrdinalIgnoreCase))),
            ["entity.vcs"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.vcs")
                || string.Equals(c.Kind, "github", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Kind, "gitlab", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Kind, "git", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("github", StringComparison.OrdinalIgnoreCase)
                        || c.Id.Contains("git", StringComparison.OrdinalIgnoreCase))),
            ["entity.canvas.raster"] = static c =>
                AppCapabilities.Satisfies(c.Provides, "entity.canvas.raster")
                || string.Equals(c.Kind, "artcraft", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Kind, "photocraft", StringComparison.OrdinalIgnoreCase)
                || (string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                    && (c.Id.Contains("photocraft", StringComparison.OrdinalIgnoreCase)
                        || c.Id.Contains("artcraft", StringComparison.OrdinalIgnoreCase))),
        };

    public async Task<bool> Satisfied(string brain, string capability, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability);

        var connections = await brains.Get<IConnectionRequests>(IConnectionRequests.Key(brain))
            .ListConnections()
            .WaitAsync(ct)
            .ConfigureAwait(false);

        if (Satisfies(connections, capability))
        {
            return true;
        }

        // Interchangeable runtime adapters (CLI / compartment / built-in entity router) can satisfy known [EntityContract] facades
        if (IsEntityContract(capability))
        {
            return ResolveEntityAdapters(connections, capability, services).Count > 0;
        }

        return false;
    }

    public static bool Satisfies(IEnumerable<ConnectionSummary> connections, string capability)
    {
        ArgumentNullException.ThrowIfNull(connections);
        if (string.IsNullOrWhiteSpace(capability))
        {
            return false;
        }

        var normalized = capability.Trim();
        var isEntity = IsEntityContract(normalized);

        foreach (var connection in connections)
        {
            if (!string.Equals(connection.Status, "connected", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (AppCapabilities.Satisfies(connection.Provides, normalized))
            {
                return true;
            }

            if (isEntity && MatchesEntityConnection(connection, normalized))
            {
                return true;
            }
        }

        return false;
    }

    internal static IReadOnlyList<EntityAdapterMatch> ResolveEntityAdapters(
        IEnumerable<ConnectionSummary> connections,
        string entityId,
        IServiceProvider? services = null)
    {
        var matches = new List<EntityAdapterMatch>();
        var normalized = entityId.Trim();

        foreach (var c in connections.Where(static c => string.Equals(c.Status, "connected", StringComparison.OrdinalIgnoreCase))
            .OrderBy(static c => c.Order))
        {
            if (!MatchesEntityConnection(c, normalized) && !AppCapabilities.Satisfies(c.Provides, normalized))
            {
                continue;
            }

            var kind = string.Equals(c.Kind, "mcp", StringComparison.OrdinalIgnoreCase)
                ? EntityAdapterBindingKind.Mcp
                : EntityAdapterBindingKind.Connector;
            matches.Add(new EntityAdapterMatch(normalized, kind, $"{c.Kind}:{c.Id}", c.Neuron));
        }

        // Built-in / CLI adapters registered in host DI
        if (services is not null)
        {
            if (string.Equals(normalized, "entity.vcs", StringComparison.Ordinal)
                && services.GetService(typeof(IntoChat.OS.Modules.Apps.DevBox.ICompartmentSlotPool)) is not null)
            {
                matches.Add(new EntityAdapterMatch(normalized, EntityAdapterBindingKind.Cli, "gh-cli-slot", null));
            }
            else if (string.Equals(normalized, "entity.docs.official", StringComparison.Ordinal))
            {
                matches.Add(new EntityAdapterMatch(normalized, EntityAdapterBindingKind.Builtin, "offline-docs-cache", null));
            }
            else if (string.Equals(normalized, "entity.canvas.raster", StringComparison.Ordinal))
            {
                matches.Add(new EntityAdapterMatch(normalized, EntityAdapterBindingKind.Builtin, "photocraft-studio", null));
            }
        }

        return matches;
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Entity contract discovery inspects contract interfaces loaded by the host runtime.")]
    internal static string[] DiscoverEntityContracts(params Assembly[] assemblies)
        => [.. assemblies
            .SelectMany(static a =>
            {
                try
                {
                    return a.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    return ex.Types.Where(static t => t is not null)!;
                }
            })
            .Where(static t => t is not null && t.IsInterface && t.IsDefined(typeof(EntityContractAttribute), inherit: false))
            .Select(static t => t!.GetCustomAttribute<EntityContractAttribute>(inherit: false)!.EntityId)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static id => id, StringComparer.Ordinal)];

    private static bool IsEntityContract(string capability)
        => capability.StartsWith("entity.", StringComparison.OrdinalIgnoreCase);

    private static bool MatchesEntityConnection(ConnectionSummary connection, string entityId)
    {
        if (EntityPredicates.TryGetValue(entityId, out var predicate))
        {
            return predicate(connection);
        }

        var suffix = entityId["entity.".Length..];
        return connection.Id.Contains(suffix, StringComparison.OrdinalIgnoreCase)
            || connection.Kind.Contains(suffix, StringComparison.OrdinalIgnoreCase)
            || AppCapabilities.Satisfies(connection.Provides, suffix);
    }
}
