using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal static class GitHubInstallationTokenMint
{
    public static Dictionary<string, string> ReadOnlyPermissions() => new(StringComparer.Ordinal)
    {
        ["contents"] = "read",
        ["pull_requests"] = "read",
        ["issues"] = "read",
        ["checks"] = "read",
        ["statuses"] = "read",
        ["metadata"] = "read",
        ["administration"] = "read",
    };

    public static Dictionary<string, string> WritePermissions(GitHubWriteScope scope) => scope switch
    {
        GitHubWriteScope.IssuesWrite => new(StringComparer.Ordinal) { ["issues"] = "write", ["metadata"] = "read" },
        GitHubWriteScope.PullRequestsWrite => new(StringComparer.Ordinal) { ["pull_requests"] = "write", ["metadata"] = "read" },
        GitHubWriteScope.ContentsWrite => new(StringComparer.Ordinal) { ["contents"] = "write", ["metadata"] = "read" },
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown GitHub write scope."),
    };

    public static bool IsMintFailure(Exception error) => error is not GitHubAccessDeniedException and not GitHubUnavailableException
        && (error is HttpRequestException or JsonException or CryptographicException or InvalidOperationException or KeyNotFoundException or ArgumentException);

    public static async Task<(string Token, DateTimeOffset Expiry, JsonElement Permissions)> MintAsync(
        HttpClient http,
        GitHubAppRegistration registration,
        TimeProvider time,
        GitHubRepository repository,
        Dictionary<string, string> permissions,
        CancellationToken cancellationToken)
    {
        var app = await registration.ReleaseAsync(cancellationToken).ConfigureAwait(false);
        if (app.AppId != repository.AppId)
        {
            throw new GitHubUnavailableException("The repository connection belongs to a different GitHub App than the registered one.");
        }

        var appJwt = CreateAppJwt(app, time.GetUtcNow());
        using var request = ConnectorHttp.Request(
            HttpMethod.Post,
            new Uri(repository.ApiHost, $"app/installations/{repository.InstallationId}/access_tokens"),
            JsonContent.Create(new GitHubInstallTokenWire([repository.RepositoryId], permissions), PluginsPascalJsonContext.Default.GitHubInstallTokenWire),
            bearer: appJwt,
            accept: null,
            headers: ApplyHeaders);
        using var response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        EnsureSuccessResponse(response);

        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false));
        return ParseMintedToken(document.RootElement, repository, time.GetUtcNow());
    }

    private static void EnsureSuccessResponse(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null
                || (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0")))))
        {
            throw new GitHubUnavailableException("GitHub App authentication is rate limited. Retry later.");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            throw new GitHubAccessDeniedException("GitHub App authentication was refused. Verify the installation, repository access and App permissions.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new GitHubUnavailableException("GitHub App authentication is temporarily unavailable.");
        }
    }

    private static (string Token, DateTimeOffset Expiry, JsonElement Permissions) ParseMintedToken(
        JsonElement json,
        GitHubRepository repository,
        DateTimeOffset now)
    {
        var token = json.GetProperty("token").GetString();
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096 || token.Any(char.IsControl)
            || !json.GetProperty("expires_at").TryGetDateTimeOffset(out var expiry) || expiry <= now.AddMinutes(2))
        {
            throw new GitHubAccessDeniedException("GitHub returned invalid installation credentials.");
        }

        if (json.TryGetProperty("repositories", out var repositories)
            && (repositories.ValueKind != JsonValueKind.Array || repositories.GetArrayLength() != 1
                || repositories[0].GetProperty("id").GetInt64() != repository.RepositoryId))
        {
            throw new GitHubAccessDeniedException("GitHub did not scope the installation token to the configured repository.");
        }

        if (!json.TryGetProperty("permissions", out var granted) || granted.ValueKind != JsonValueKind.Object)
        {
            throw new GitHubAccessDeniedException("GitHub did not grant valid installation token permissions.");
        }

        return (token, expiry, granted.Clone());
    }

    public static string CreateAppJwt(GitHubAppCredentials app, DateTimeOffset now)
    {
        var header = Base64Url.EncodeToString("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"u8);
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            new GitHubAppJwtWire(now.AddSeconds(-60).ToUnixTimeSeconds(), now.AddMinutes(9).ToUnixTimeSeconds(), app.AppId.ToString(CultureInfo.InvariantCulture)),
            PluginsPascalJsonContext.Default.GitHubAppJwtWire);
        var payload = Base64Url.EncodeToString(payloadBytes);
        using var rsa = RSA.Create();
        rsa.ImportFromPem(app.PrivateKeyPem);
        var message = $"{header}.{payload}";
        var signature = Base64Url.EncodeToString(rsa.SignData(Encoding.ASCII.GetBytes(message), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        return $"{message}.{signature}";
    }

    public static void ApplyHeaders(HttpRequestHeaders headers) => ConnectorHttp.GitHubHeaders(headers);
}
