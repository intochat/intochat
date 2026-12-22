using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Requests;

namespace DigitalBrain.Capabilities.Connections.Catalog;

internal static class ConnectionCatalogProjection
{
    public static ConnectionRow ToRow(IConnectorOffers offers, CatalogRow row)
    {
        var connector = offers.Declared.FirstOrDefault(c => string.Equals(c.Id, row.ConnectorId, StringComparison.Ordinal));
        var baseName = connector?.DisplayName ?? row.ConnectorId;
        var display = !string.IsNullOrWhiteSpace(row.DisplayName) ? row.DisplayName!
            : string.Equals(row.ConnectionId, "main", StringComparison.OrdinalIgnoreCase) ? baseName : $"{baseName} · {row.ConnectionId}";
        return new ConnectionRow(
            row.Key, row.ConnectorId, row.ConnectionId, display, row.Endpoint ?? row.Account ?? row.ConnectionId,
            row.Status, row.Detail, row.ToolCount,
            connector?.IsToolServer == true ? ConnectionKind.ToolServer : ConnectionKind.Account,
            [.. offers.ProvidesOf(row.ConnectorId).Select(c => c.ToString())], row.LastProbedAt);
    }

    public static async Task<ConnectorOfferRow[]> OffersAsync(
        ConnectionCatalog state, IConnectorOffers offers, IDeploymentCredentials? credentials)
    {
        var snapshots = new Dictionary<string, IntegrationSnapshot>(StringComparer.Ordinal);
        if (credentials is not null)
        {
            foreach (var integration in offers.Offered.Where(static c => c.AuthMethods.Length > 0).SelectMany(Dependencies).Distinct(StringComparer.Ordinal))
            {
                try { snapshots[integration] = await credentials.ReadAsync(integration).ConfigureAwait(true); }
                catch (Exception error) when (error is not OperationCanceledException) { snapshots.Remove(integration); }
            }
        }
        return [.. offers.Offered.Where(static c => c.AuthMethods.Length > 0).Select(c => OfferOf(state, c, snapshots))];
    }

    private static ConnectorOfferRow OfferOf(ConnectionCatalog state, ConnectorDefinition connector, IReadOnlyDictionary<string, IntegrationSnapshot> snapshots)
    {
        var existing = state.Rows
            .Where(row => string.Equals(row.ConnectorId, connector.Id, StringComparison.Ordinal))
            .OrderBy(row => row.Status == ConnectionStatus.Connected ? 0 : 1)
            .FirstOrDefault();
        var methods = connector.AuthMethods.Select(id => MethodOf(connector, id, snapshots)).ToArray();
        return new ConnectorOfferRow(connector.Id, connector.DisplayName, existing?.Account, HasNeuron: true, methods, existing?.ConnectionId, existing?.Status);
    }

    private static AuthMethodRow MethodOf(ConnectorDefinition connector, string authMethodId, IReadOnlyDictionary<string, IntegrationSnapshot> snapshots)
    {
        var ready = ConnectorAvailability.IsMethodAvailable(connector, authMethodId, snapshots);
        if (connector.OAuthMethods.Any(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal)))
        {
            return new AuthMethodRow(authMethodId, "Sign in", "oauth", ready, ready ? null : $"Sign-in for {connector.DisplayName} is not configured by this deployment.");
        }
        if (connector.DeviceMethods.FirstOrDefault(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal)) is { } device)
        {
            return new AuthMethodRow(authMethodId, device.DisplayName ?? "Sign in", "device", ready, ready ? null : $"Sign-in for {connector.DisplayName} is not configured by this deployment.");
        }
        return new AuthMethodRow(authMethodId, "Connect", "credential", ready, null);
    }

    private static IEnumerable<string> Dependencies(ConnectorDefinition connector)
    {
        foreach (var id in connector.RequiredIntegrations.Concat(connector.OptionalIntegrations)) { yield return id; }
        foreach (var method in connector.OAuthMethods) { yield return method.IntegrationId; }
        foreach (var method in connector.DeviceMethods) { if (!string.IsNullOrWhiteSpace(method.IntegrationId)) { yield return method.IntegrationId!; } }
    }

    public static ConnectionSummary[] BuildSummaries(ConnectionCatalog state, IConnectorOffers offers)
    {
        var rows = Ordered(state, state.Rows);
        var result = new ConnectionSummary[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            result[i] = new ConnectionSummary(row.ConnectorId, row.ConnectionId, row.Key, row.Status.ToString().ToLowerInvariant(), row.Account ?? row.ConnectionId, row.LastProbedAt)
            {
                Provides = [.. offers.ProvidesOf(row.ConnectorId).Select(c => c.ToString())],
                Order = i,
            };
        }
        return result;
    }

    public static List<CatalogRow> Ordered(ConnectionCatalog state, IEnumerable<CatalogRow> rows)
    {
        var rowMap = rows.ToDictionary(r => r.Key, StringComparer.Ordinal);
        var ordered = new List<CatalogRow>();
        foreach (var key in state.Order) { if (rowMap.Remove(key, out var row)) { ordered.Add(row); } }
        ordered.AddRange(rowMap.Values);
        return ordered;
    }

    public static IEnumerable<string> OrderedKeys(ConnectionCatalog state, IEnumerable<string> keys)
    {
        var all = keys.ToList();
        var present = all.ToHashSet(StringComparer.Ordinal);
        return state.Order.Where(present.Contains).Concat(all.Where(key => !state.Order.Contains(key, StringComparer.Ordinal))).Distinct(StringComparer.Ordinal);
    }
}
