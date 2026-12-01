using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Integrations;

namespace IntoChat.OS.Modules.Devices.Link;

// The desktop side of IntoChat Cloud's integrations broker (BrokerRoutes, BrokerJson). Every call is signed with this machine's
// device link, so the cloud knows which owner and circle it serves. A kernel without a device link has no broker.
internal sealed class CloudIntegrationBroker(CloudClient cloud, DeviceCredentials credentials) : IIntegrationCloudBroker
{
    public async ValueTask<bool> IsAvailableAsync(CancellationToken ct = default)
        => await credentials.Read(ct).ConfigureAwait(false) is not null;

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
        if (response.StatusCode == HttpStatusCode.Forbidden && string.Equals(ErrorOf(body), BrokerRoutes.NotGrantOwner, StringComparison.Ordinal))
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

    private static string? ErrorOf(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String
                ? error.GetString()
                : null;
        }
        catch (JsonException) { return null; }
    }

    public Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, BrokerRoutes.InstallationToken, request, BrokerJson.Default.BrokerInstallationTokenRequest, BrokerJson.Default.BrokerInstallationToken, ct);

    public Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, BrokerRoutes.OAuthStart(service), request, BrokerJson.Default.BrokerOAuthStartRequest, BrokerJson.Default.BrokerOAuthStart, ct);

    // 202 means the browser has not come back yet.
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
        using var response = await SendRawAsync(HttpMethod.Delete,
            BrokerRoutes.GitHubHooks + "?installationId=" + installationId.ToString(CultureInfo.InvariantCulture), null, ct).ConfigureAwait(false);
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

    private Task<HttpResponseMessage> SendRawAsync(HttpMethod method, string route, byte[]? body, CancellationToken ct)
        => cloud.SendSignedAsync(method, route, body is null ? null : () =>
        {
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = Encoding.UTF8.WebName };
            return content;
        }, ct);
}
