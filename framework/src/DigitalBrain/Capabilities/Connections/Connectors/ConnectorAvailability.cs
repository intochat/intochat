using DigitalBrain.Capabilities.Connections.Integrations;

namespace DigitalBrain.Capabilities.Connections.Connectors;

// Whether one auth method of one connector can run against the deployment's registrations.
// A credential method (pat, bearer-token) never needs a deployment credential; a device flow
// with a public client id works without one; a confidential OAuth client must be ready.
public static class ConnectorAvailability
{
    public static bool IsMethodAvailable(
        ConnectorDefinition connector,
        string authMethodId,
        IReadOnlyDictionary<string, IntegrationSnapshot> snapshots)
    {
        ArgumentNullException.ThrowIfNull(connector);
        ArgumentNullException.ThrowIfNull(snapshots);

        if (connector.OAuthMethods.FirstOrDefault(method => string.Equals(method.Id, authMethodId, StringComparison.Ordinal)) is { } oauth)
        {
            return snapshots.TryGetValue(oauth.IntegrationId, out var snapshot) && snapshot.Status == IntegrationStatus.Ready;
        }

        if (connector.DeviceMethods.FirstOrDefault(method => string.Equals(method.Id, authMethodId, StringComparison.Ordinal)) is { } device)
        {
            if (!string.IsNullOrWhiteSpace(device.DefaultClientId))
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(device.IntegrationId)
                || !snapshots.TryGetValue(device.IntegrationId, out var snapshot))
            {
                return false;
            }

            // A public device flow only needs a non-secret ClientId.
            return snapshot.Status == IntegrationStatus.Ready
                || (snapshot.Settings.TryGetValue(device.ClientIdField, out var clientId) && !string.IsNullOrWhiteSpace(clientId));
        }

        return true;
    }
}
