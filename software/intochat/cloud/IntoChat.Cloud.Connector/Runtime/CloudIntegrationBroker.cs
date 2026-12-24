using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.Modules.Devices.Link;
using IntoChat.Sdk.Wire.Cloud;

namespace IntoChat.Software.IntoChat.Cloud;

internal sealed class CloudIntegrationBroker(HttpClient http, IDeviceLinkCredentialsProvider credentials) : IIntegrationCloudBroker
{
    public ValueTask<bool> IsAvailableAsync(CancellationToken ct = default)
        => ValueTask.FromResult(credentials.TryGetServerUri() is not null);

    public Task<BrokerTokens> RefreshTokenAsync(string service, string refreshToken, CancellationToken ct = default)
    {
        if (service is not ("github" or "linear")) { throw new ArgumentOutOfRangeException(nameof(service), service, "The broker refreshes GitHub and Linear tokens."); }
        ArgumentException.ThrowIfNullOrWhiteSpace(refreshToken);
        return SendAsync(HttpMethod.Post, BrokerRoutes.TokenRefresh(service), new BrokerTokenRefreshRequest(refreshToken), BrokerJson.Default.BrokerTokenRefreshRequest, BrokerJson.Default.BrokerTokens, ct);
    }

    public async Task<BrokerRevocation> RevokeTokenAsync(string service, BrokerTokenRevokeRequest request, CancellationToken ct = default)
    {
        if (service is not ("github" or "linear")) { throw new ArgumentOutOfRangeException(nameof(service), service, "The broker revokes GitHub and Linear tokens."); }
        ArgumentNullException.ThrowIfNull(request);
        using var response = await SendRawAsync(HttpMethod.Post, BrokerRoutes.TokenRevoke(service),
            JsonSerializer.SerializeToUtf8Bytes(request, BrokerJson.Default.BrokerTokenRevokeRequest), ct).ConfigureAwait(false);
        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Forbidden && string.Equals(ErrorOf(body)?.Error, BrokerRoutes.NotGrantOwner, StringComparison.Ordinal))
        {
            return BrokerRevocation.NotGrantOwner;
        }

        if (!response.IsSuccessStatusCode) { return BrokerRevocation.NotRevoked; }
        try
        {
            return JsonSerializer.Deserialize(body, BrokerJson.Default.BrokerTokenRevoked)?.Revoked == true ? BrokerRevocation.Revoked : BrokerRevocation.NotRevoked;
        }
        catch (JsonException) { return BrokerRevocation.NotRevoked; }
    }

    private static BrokerError? ErrorOf(string body)
    {
        try { return JsonSerializer.Deserialize(body, BrokerJson.Default.BrokerError); }
        catch (JsonException) { return null; }
    }

    public Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, BrokerRoutes.InstallationToken, request, BrokerJson.Default.BrokerInstallationTokenRequest, BrokerJson.Default.BrokerInstallationToken, ct);

    public Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, BrokerRoutes.OAuthStart(service), request, BrokerJson.Default.BrokerOAuthStartRequest, BrokerJson.Default.BrokerOAuthStart, ct);

    public async Task<BrokerTokens?> CompleteOAuthAsync(string service, BrokerOAuthCompleteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var response = await SendRawAsync(HttpMethod.Post, BrokerRoutes.OAuthComplete(service),
            JsonSerializer.SerializeToUtf8Bytes(request, BrokerJson.Default.BrokerOAuthCompleteRequest), ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Accepted) { return null; }
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), BrokerJson.Default.BrokerTokens);
    }

    public Task<GitHubHookRegistered> RegisterGitHubHookAsync(GitHubHookRegistration registration, CancellationToken ct = default)
        => SendAsync(HttpMethod.Put, BrokerRoutes.GitHubHooks, registration, BrokerJson.Default.GitHubHookRegistration, BrokerJson.Default.GitHubHookRegistered, ct);

    public async Task<bool> UnregisterGitHubHookAsync(long installationId, CancellationToken ct = default)
    {
        using var response = await SendRawAsync(HttpMethod.Delete, BrokerRoutes.GitHubHooksFor(installationId), null, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) { return false; }
        response.EnsureSuccessStatusCode();
        return true;
    }

    public async Task<int> CatchUpGitHubAsync(long installationId, DateTimeOffset since, CancellationToken ct = default)
        => (await SendAsync(HttpMethod.Post, BrokerRoutes.GitHubCatchUp, new GitHubCatchUpRequest(installationId, since),
            BrokerJson.Default.GitHubCatchUpRequest, BrokerJson.Default.GitHubCatchUp, ct).ConfigureAwait(false)).Redelivered;

    private async Task<TResponse> SendAsync<TRequest, TResponse>(HttpMethod method, string route, TRequest request, JsonTypeInfo<TRequest> requestJson, JsonTypeInfo<TResponse> responseJson, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var response = await SendRawAsync(method, route, JsonSerializer.SerializeToUtf8Bytes(request, requestJson), ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return JsonSerializer.Deserialize(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false), responseJson)
            ?? throw new InvalidDataException($"The cloud answered {route} with nothing.");
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string route, byte[]? body, CancellationToken ct)
    {
        var server = credentials.TryGetServerUri()
            ?? throw new InvalidOperationException("Device is not linked to IntoChat Cloud.");
        var requestUri = new Uri(server, route);
        using var request = new HttpRequestMessage(method, requestUri);
        if (body is not null)
        {
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = Encoding.UTF8.WebName };
            request.Content = content;
        }

        if (!await credentials.TryAuthorizeRequestAsync(request, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Failed to authorize request with IntoChat Cloud device credentials.");
        }

        return await http.SendAsync(request, ct).ConfigureAwait(false);
    }
}
