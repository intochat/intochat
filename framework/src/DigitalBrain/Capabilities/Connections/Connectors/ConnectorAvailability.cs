using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Capabilities.Connections.Connectors;

public static class ConnectorAvailability
{
    public static bool IsMethodAvailable(ConnectorDefinition connector, string authMethodId, IReadOnlyDictionary<string, IntegrationSnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(connector);
        ArgumentNullException.ThrowIfNull(snapshots);
        if (connector.OAuthMethods.FirstOrDefault(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal)) is { } oauth)
        {
            return snapshots.TryGetValue(oauth.IntegrationId, out var snapshot) && snapshot.Status == IntegrationStatus.Ready;
        }
        if (connector.DeviceMethods.FirstOrDefault(m => string.Equals(m.Id, authMethodId, StringComparison.Ordinal)) is { } device)
        {
            if (!string.IsNullOrWhiteSpace(device.DefaultClientId)) { return true; }
            if (string.IsNullOrWhiteSpace(device.IntegrationId) || !snapshots.TryGetValue(device.IntegrationId, out var snapshot)) { return false; }
            return snapshot.Status == IntegrationStatus.Ready
                || (snapshot.Settings.TryGetValue(device.ClientIdField, out var clientId) && !string.IsNullOrWhiteSpace(clientId));
        }
        return true;
    }
}
