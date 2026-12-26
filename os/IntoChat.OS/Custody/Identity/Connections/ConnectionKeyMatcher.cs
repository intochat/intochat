using IntoChat.Capabilities.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Orleans;

namespace IntoChat.Identity.Connections;

internal static class ConnectionKeyMatcher
{
    internal static string ResolveTargetKey(string brainScope, string connectorId, string connectionIdOrKey)
    {
        var unescaped = Uri.UnescapeDataString(connectionIdOrKey);
        if (ConnectionKeys.TryParse(unescaped, out var parsed)
            && string.Equals(parsed.BrainId, brainScope, StringComparison.Ordinal)
            && string.Equals(parsed.ConnectorId, connectorId, StringComparison.Ordinal))
        {
            return ConnectionKeys.For(parsed.BrainId, parsed.ConnectorId, parsed.ConnectionId);
        }

        return ConnectionKeys.For(brainScope, connectorId, connectionIdOrKey);
    }

    internal static async Task<string[]> TrackedAsync(
        AuthorityNeurons neurons, string connectionId, string? connectorId = null, string? connectionKey = null, string? scopeOverride = null)
    {
        var scope = scopeOverride ?? IntoChat.Sdk.Identity.Access.OrleansCallerAmbient.CurrentBrainId();
        var catalog = await neurons.Connections(scope).Read();
        return FilterTrackedKeys(catalog.Rows.Select(r => r.Key), scope, connectionId, connectorId, connectionKey);
    }

    public static string[] FilterTrackedKeys(
        IEnumerable<string> trackedKeys, string brainScope, string connectionId, string? connectorId = null, string? connectionKey = null)
    {
        ArgumentNullException.ThrowIfNull(trackedKeys);
        if (!string.IsNullOrWhiteSpace(connectionKey) && ConnectionKeys.TryParse(connectionKey, out var explicitKey))
        {
            return MatchExactKey(trackedKeys, brainScope, explicitKey.BrainId, explicitKey.ConnectorId, explicitKey.ConnectionId);
        }

        var unescaped = Uri.UnescapeDataString(connectionId);
        if (ConnectionKeys.TryParse(unescaped, out var parsedId))
        {
            return MatchExactKey(trackedKeys, brainScope, parsedId.BrainId, parsedId.ConnectorId, parsedId.ConnectionId);
        }

        return [.. trackedKeys.Where(key =>
        {
            var parsed = ConnectionKeys.Parse(key);
            return string.Equals(parsed.ConnectionId, connectionId, StringComparison.Ordinal)
                && (string.IsNullOrWhiteSpace(connectorId) || string.Equals(parsed.ConnectorId, connectorId, StringComparison.Ordinal));
        })];
    }

    private static string[] MatchExactKey(
        IEnumerable<string> trackedKeys, string brainScope, string keyBrainId, string keyConnectorId, string keyConnectionId)
    {
        if (!string.Equals(keyBrainId, brainScope, StringComparison.Ordinal)) { return []; }
        var canonical = ConnectionKeys.For(keyBrainId, keyConnectorId, keyConnectionId);
        return [.. trackedKeys.Where(candidate => string.Equals(candidate, canonical, StringComparison.Ordinal))];
    }
}
