using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Modules.Integrations;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

// Refreshes an expiring GitHub App user token (ghu_, eight hours). GitHub's refresh grant needs the App's client secret, so a
// host that holds it (cloud) refreshes directly, and a desktop asks the cloud token broker, which adds the secret and returns
// the rotated pair. GitHub answers a refused refresh with HTTP 200 and an "error" field.
internal sealed class GitHubTokenRefresher(
    GitHubAppRegistration registration,
    IHttpClientFactory clients,
    IOptions<OAuthConnectionsOptions> oauth,
    IIntegrationCloudBroker? broker = null,
    TimeProvider? time = null)
{
    private readonly TimeProvider clock = time ?? TimeProvider.System;

    internal const string TokenEndpoint = "https://github.com/login/oauth/access_token";

    public async Task<OAuthGrant> RefreshAsync(string brain, string authMethodId, string refreshToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        if (await registration.ReadOAuthClientAsync(ct).ConfigureAwait(false) is { } client)
        {
            return await RefreshDirectAsync(client.ClientId, client.ClientSecret, authMethodId, refreshToken, ct).ConfigureAwait(false);
        }

        if (broker is not null && await broker.IsAvailableAsync(ct).ConfigureAwait(false))
        {
            BrokerTokens token;
            try { token = await broker.RefreshTokenAsync(GitHubModule.ManifestName, refreshToken, ct).ConfigureAwait(false); }
            // 400 is GitHub refusing the refresh token; a 401 is the device link, not this connection, so it only retries later.
            catch (HttpRequestException error) when (error.StatusCode is System.Net.HttpStatusCode.BadRequest)
            { throw new OAuthTokenExchangeException(OAuthTokenFailure.ReconsentRequired); }
            catch (HttpRequestException) { throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable); }
            if (string.IsNullOrWhiteSpace(token.AccessToken)) { throw new OAuthTokenExchangeException(OAuthTokenFailure.InvalidResponse); }
            DateTimeOffset? expiresAt = token.ExpiresIn is > 0 and <= (long)OAuthHttpProtocol.MaxExpiresInSeconds
                ? clock.GetUtcNow().AddSeconds(token.ExpiresIn.Value)
                : null;
            return new OAuthGrant(authMethodId, token.AccessToken, token.RefreshToken, expiresAt, "", null, "{}");
        }

        // Neither the client secret nor a cloud link: the person signs in again when the token lapses.
        throw new OAuthTokenExchangeException(OAuthTokenFailure.ReconsentRequired);
    }

    private async Task<OAuthGrant> RefreshDirectAsync(string clientId, string clientSecret, string authMethodId, string refreshToken, CancellationToken ct)
    {
        var endpoint = oauth.Value.TokenEndpoints.TryGetValue(GitHubModule.ManifestName, out var configured) ? configured : TokenEndpoint;
        var response = await OAuthHttpProtocol.PostFormAsync(
            clients,
            GitHubUserAccess.HttpClientName,
            new Uri(endpoint),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken,
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
            },
            clock,
            static request => request.Headers.Accept.ParseAdd("application/json"),
            ct).ConfigureAwait(false);
        using var json = OAuthHttpProtocol.ParseJsonObject(response.Body);
        var root = json.RootElement;
        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
        {
            throw new OAuthTokenExchangeException(error.GetString() is "bad_refresh_token" or "invalid_grant" or "unauthorized_client"
                ? OAuthTokenFailure.ReconsentRequired
                : OAuthTokenFailure.Unavailable);
        }

        if (!response.IsSuccessStatusCode) { throw new OAuthTokenExchangeException(OAuthTokenFailure.Unavailable); }
        return OAuthHttpProtocol.ParseTokenGrant(root, response.Body, authMethodId, [], target: null, clock);
    }
}
