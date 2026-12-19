using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Modules.Integrations;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed class GitHubTokenRefresher(
    GitHubAppRegistration registration,
    IHttpClientFactory clients,
    IOptions<OAuthConnectionsOptions> oauth,
    IIntegrationCloudBroker? broker = null,
    TimeProvider? time = null)
{
    private readonly TimeProvider _clock = time ?? TimeProvider.System;

    internal const string TokenEndpoint = "https://github.com/login/oauth/access_token";

    public async Task<OAuthGrant> RefreshAsync(string brain, string authMethodId, string refreshToken, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brain);
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        if (await registration.ReadOAuthClientAsync(ct).ConfigureAwait(false) is { } client)
        {
            return await RefreshDirectAsync(client.ClientId, client.ClientSecret, authMethodId, refreshToken, ct).ConfigureAwait(false);
        }

        return await broker.TryRefreshBrokerGrantAsync(GitHubModule.ManifestName, authMethodId, refreshToken, _clock, ct).ConfigureAwait(false)
            ?? throw new OAuthTokenExchangeException(OAuthTokenFailure.ReconsentRequired);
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
            _clock,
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
        return OAuthHttpProtocol.ParseTokenGrant(root, response.Body, authMethodId, [], target: null, _clock);
    }
}
