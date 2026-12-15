using System.Net;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http.Connections.OAuth;

namespace IntoChat.OS.Modules.Integrations;

// A desktop holds no client secret for a service whose refresh grant needs one: with a cloud link it refreshes through the
// IntoChat Cloud token broker, which adds the secret and returns the rotated pair.
internal static class BrokeredRefresh
{
    // The rotated grant, or null when there is no cloud link to ask. A 400 is the service refusing the refresh token, so the
    // person signs in again; anything else (a 401 is the device link, not this connection) only retries later.
    public static async Task<OAuthGrant?> TryRefreshGrantAsync(
        this IIntegrationCloudBroker? broker,
        string service,
        string authMethodId,
        string refreshToken,
        TimeProvider clock,
        CancellationToken ct)
    {
        if (broker is null || !await broker.IsAvailableAsync(ct).ConfigureAwait(false)) { return null; }
        BrokerTokens token;
        try { token = await broker.RefreshTokenAsync(service, refreshToken, ct).ConfigureAwait(false); }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.BadRequest)
        { throw new OAuthTokenExchangeException(OAuthTokenFailure.ReconsentRequired); }
        catch (HttpRequestException) { throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable); }
        if (string.IsNullOrWhiteSpace(token.AccessToken)) { throw new OAuthTokenExchangeException(OAuthTokenFailure.InvalidResponse); }
        DateTimeOffset? expiresAt = token.ExpiresIn is > 0 and <= (long)OAuthHttpProtocol.MaxExpiresInSeconds
            ? clock.GetUtcNow().AddSeconds(token.ExpiresIn.Value)
            : null;
        return new OAuthGrant(authMethodId, token.AccessToken, token.RefreshToken, expiresAt, token.Scope ?? "", null, "{}");
    }
}
