using System.Net;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Modules.Integrations;

namespace IntoChat.OS.Modules.Plugins.ConnectorKit;

internal static class BrokeredGrantRefresh
{
    public static async Task<OAuthGrant?> TryRefreshBrokerGrantAsync(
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
