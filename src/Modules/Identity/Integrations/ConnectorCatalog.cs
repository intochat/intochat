using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Kernel;
using IntoChat.OS.Host.Modules;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.Integrations;

internal sealed record ConfigureRegistrationInput(Dictionary<string, string>? Values);

internal sealed record IntegrationCatalogEntry(string Id, string DisplayName, string Status, string[] MissingFields);

internal sealed record ConnectorCatalogEntry(
    string Id,
    string DisplayName,
    string[] AuthMethods,
    string[] RequiredIntegrations,
    string[] OptionalIntegrations,
    string ExternalSystem,
    string[] AvailableAuthMethods);

internal static class IntegrationCatalog
{
    public static async Task<IntegrationCatalogEntry[]> ListAsync(
        IReadOnlyList<IntegrationSchema> definitions, AuthorityNeurons neurons, CancellationToken cancellationToken)
    {
        using var own = neurons.Own();
        var entries = new List<IntegrationCatalogEntry>(definitions.Count);
        foreach (var definition in definitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = await neurons.Integration(definition.Id).Read();
            entries.Add(new IntegrationCatalogEntry(definition.Id, definition.DisplayName, snapshot.Status.ToString(), snapshot.MissingFields));
        }

        return [.. entries];
    }
}

internal sealed class ConnectorCatalog(IReadOnlyList<ConnectorDefinition> connectors, AuthorityNeurons neurons, ILogger<ConnectorCatalog> logger)
{
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly Dictionary<string, IntegrationSnapshot> _snapshots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _availability = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ConnectorCatalogEntry> _entries = new(StringComparer.Ordinal);

    public async Task<ConnectorCatalogEntry[]> ListAsync(CancellationToken cancellationToken)
    {
        await _refresh.WaitAsync(cancellationToken);
        try
        {
            using var own = neurons.AsIdentityModule();
            await RefreshDependencySnapshotsAsync(cancellationToken).ConfigureAwait(false);
            var result = new List<ConnectorCatalogEntry>();
            foreach (var connector in connectors)
            {
                if (TryBuildConnectorEntry(connector) is { } entry) { result.Add(entry); }
            }

            return [.. result];
        }
        finally { _refresh.Release(); }
    }

    private async Task RefreshDependencySnapshotsAsync(CancellationToken cancellationToken)
    {
        var dependencies = connectors
            .SelectMany(c => c.RequiredIntegrations
                .Concat(c.OptionalIntegrations)
                .Concat(c.OAuthMethods.Select(m => m.IntegrationId))
                .Concat(c.DeviceMethods.Select(m => m.IntegrationId).Where(id => !string.IsNullOrWhiteSpace(id)).Cast<string>()))
            .Distinct(StringComparer.Ordinal);

        foreach (var dependency in dependencies)
        {
            var snapshot = await neurons.Integration(dependency).Read().WaitAsync(cancellationToken);
            if (!_snapshots.TryGetValue(dependency, out var previous) || previous.Revision != snapshot.Revision || previous.Status != snapshot.Status)
            {
                _snapshots[dependency] = snapshot;
            }
        }
    }

    private ConnectorCatalogEntry? TryBuildConnectorEntry(ConnectorDefinition connector)
    {
        var availableMethods = connector.AuthMethods.Where(authMethodId => IsMethodAvailable(connector, authMethodId, _snapshots)).ToArray();
        var ready = availableMethods.Length > 0;
        if (!ready && (!_availability.TryGetValue(connector.Id, out var wasReady) || wasReady))
        {
            LogUnavailableConnector(connector);
        }

        _availability[connector.Id] = ready;
        if (!ready) { _entries.Remove(connector.Id); return null; }

        if (!_entries.TryGetValue(connector.Id, out var entry) || !entry.AvailableAuthMethods.SequenceEqual(availableMethods, StringComparer.Ordinal))
        {
            entry = new(connector.Id, connector.DisplayName, connector.AuthMethods, connector.RequiredIntegrations, connector.OptionalIntegrations, connector.ExternalSystem, availableMethods);
            _entries[connector.Id] = entry;
        }

        return entry;
    }

    private void LogUnavailableConnector(ConnectorDefinition connector)
    {
        var unavailable = connector.RequiredIntegrations
            .Concat(connector.OAuthMethods.Select(m => m.IntegrationId))
            .Concat(connector.DeviceMethods.Select(m => m.IntegrationId).Where(id => !string.IsNullOrWhiteSpace(id)).Cast<string>())
            .Distinct(StringComparer.Ordinal)
            .Where(id => _snapshots.TryGetValue(id, out var snap) && snap.Status != IntegrationStatus.Ready)
            .Select(id => _snapshots[id]);
        logger.LogWarning("Connector {ConnectorId} is unavailable: {Dependencies}", connector.Id,
            string.Join("; ", unavailable.Select(s => $"Integration {s.IntegrationId} is {s.Status}; missing fields: {string.Join(", ", s.MissingFields)}")));
    }

    internal static bool IsMethodAvailable(ConnectorDefinition connector, string authMethodId, IReadOnlyDictionary<string, IntegrationSnapshot> snapshots)
        => ConnectorAvailability.IsMethodAvailable(connector, authMethodId, snapshots);
}

internal static class IntegrationDiscovery
{
    public static IReadOnlyList<IntegrationSchema> Collect(IEnumerable<OsModule> modules)
    {
        var found = new List<IntegrationSchema>();
        var seen = new HashSet<Type>();
        foreach (var module in modules)
        {
            if (seen.Add(module.Type)) { found.AddRange(Declared(module.Type)); }
        }

        var duplicate = found.GroupBy(definition => definition.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1);
        return duplicate is not null
            ? throw new InvalidOperationException($"Integration '{duplicate.Key}' is declared by more than one module.")
            : found;
    }

    internal static IEnumerable<IntegrationSchema> Declared(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicFields)] Type module)
        => OsModule.ReadSchemas(module);
}

internal static class ConnectorDiscovery
{
    internal static ConnectorDefinition[] Collect(ModuleInventory inventory, IReadOnlyList<IntegrationSchema> schemas)
    {
        var connectors = inventory.DeclaredConnectors();
        Validate(connectors, schemas);
        return connectors;
    }

    internal static void Validate(ConnectorDefinition[] connectors, IReadOnlyList<IntegrationSchema> schemas)
    {
        if (connectors.GroupBy(c => c.Id, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            throw new InvalidOperationException("Connector identifiers must be unique.");
        }

        foreach (var connector in connectors) { ValidateConnector(connector, schemas); }
    }

    private static void ValidateConnector(ConnectorDefinition connector, IReadOnlyList<IntegrationSchema> schemas)
    {
        _ = IntegrationSchema.For(connector.Id, connector.DisplayName);
        if (connector.AuthMethods.Length == 0 || connector.AuthMethods.Any(string.IsNullOrWhiteSpace)
            || connector.AuthMethods.Distinct(StringComparer.Ordinal).Count() != connector.AuthMethods.Length)
        {
            throw new InvalidOperationException($"Connector '{connector.Id}' must declare distinct authentication methods.");
        }

        ValidateConnectorMethods(connector);
        foreach (var id in connector.RequiredIntegrations.Concat(connector.OptionalIntegrations))
        {
            if (!schemas.Any(s => s.Id == id)) { throw new InvalidOperationException($"Connector '{connector.Id}' requires undeclared Integration '{id}'."); }
        }
    }

    private static void ValidateConnectorMethods(ConnectorDefinition connector)
    {
        var declaredIntegrations = connector.RequiredIntegrations.Concat(connector.OptionalIntegrations).ToHashSet(StringComparer.Ordinal);
        foreach (var method in connector.OAuthMethods)
        {
            if (!connector.AuthMethods.Contains(method.Id, StringComparer.Ordinal))
            { throw new InvalidOperationException($"Connector '{connector.Id}' declares OAuth method '{method.Id}' outside its authentication methods."); }
            if (!declaredIntegrations.Contains(method.IntegrationId))
            { throw new InvalidOperationException($"Connector '{connector.Id}' OAuth method '{method.Id}' names an undeclared Integration '{method.IntegrationId}'."); }
        }

        foreach (var method in connector.DeviceMethods)
        {
            if (!connector.AuthMethods.Contains(method.Id, StringComparer.Ordinal))
            { throw new InvalidOperationException($"Connector '{connector.Id}' declares OAuth device method '{method.Id}' outside its authentication methods."); }
            if (connector.OAuthMethods.Any(oauth => string.Equals(oauth.Id, method.Id, StringComparison.Ordinal)))
            { throw new InvalidOperationException($"Connector '{connector.Id}' cannot declare '{method.Id}' as both an OAuthMethod and an OAuthDeviceMethod."); }
            if (!string.IsNullOrWhiteSpace(method.IntegrationId) && !declaredIntegrations.Contains(method.IntegrationId))
            { throw new InvalidOperationException($"Connector '{connector.Id}' OAuth device method '{method.Id}' names an undeclared Integration '{method.IntegrationId}'."); }
        }
    }
}
