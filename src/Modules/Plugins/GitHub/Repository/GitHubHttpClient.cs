using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Plugins.ConnectorKit;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Microsoft.GitHub;

internal sealed partial class GitHubHttpClient(
    GitHubInstallationTokens tokens,
    IEgress egress,
    TimeProvider time,
    ILogger logger)
{
    public static readonly ActivitySource Activities = new("IntoChat.OS.GitHub");

    public TimeProvider Time => time;
    public ILogger Logger => logger;

    private HttpClient Client() => egress.Client(GitHubRepositorySource.HttpClientName);

    public async Task<ApiPage<T>> GetAsync<T>(GitHubRepository repository, string path, CancellationToken token)
    {
        try
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var bearer = repository.IsDirectToken
                    ? GitHubCredentialScope.RequirePersonalAccessToken(repository.Key)
                    : await tokens.GetTokenAsync(repository, refresh: attempt > 0, token).ConfigureAwait(false);
                using var request = ConnectorHttp.Request(HttpMethod.Get, new Uri(repository.ApiHost, path), bearer: bearer, accept: null, headers: ConnectorHttp.GitHubHeaders);
                using var response = await Client().SendAsync(request, token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && !repository.IsDirectToken) { continue; }
                EnsureReadResponse(response);
                var rawJson = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var typeInfo = PluginsPascalJsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
                    ?? throw new InvalidOperationException($"Type '{typeof(T).FullName}' is not registered in {nameof(PluginsPascalJsonContext)}.");
                var body = JsonSerializer.Deserialize(rawJson, typeInfo) ?? throw InvalidEvidence();
                return new ApiPage<T>(body, ConnectorHttp.TryGetNextLink(response.Headers) is not null);
            }
        }
        catch (Exception error) when (error is HttpRequestException or JsonException)
        {
            throw new GitHubUnavailableException("GitHub repository evidence could not be read.");
        }

        throw new GitHubAccessDeniedException("GitHub rejected the refreshed installation credentials.");
    }

    private static void EnsureReadResponse(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.TooManyRequests || (response.StatusCode == HttpStatusCode.Forbidden && IsRateLimited(response)))
        {
            throw new GitHubUnavailableException("GitHub repository evidence is unavailable. Retry after rate limiting clears.");
        }

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            throw new GitHubAccessDeniedException("GitHub repository evidence is unavailable. Verify repository access or retry after rate limiting clears.");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new GitHubUnavailableException("GitHub repository evidence is unavailable. Verify repository access or retry after rate limiting clears.");
        }
    }

    public Task<string> GetWriteBearerAsync(GitHubRepository repository, GitHubWriteScope scope, CancellationToken cancellationToken)
        => repository.IsDirectToken
            ? Task.FromResult(GitHubCredentialScope.RequirePersonalAccessToken(repository.Key))
            : tokens.GetWriteTokenAsync(repository, scope, cancellationToken);

    public async Task<HttpResponseMessage> SendRawWriteAsync(
        GitHubRepository repository, string bearer, HttpMethod method, string endpoint,
        string? payloadJson, string unavailableMessage, CancellationToken cancellationToken)
    {
        var content = payloadJson is null ? null : new StringContent(payloadJson, Encoding.UTF8, "application/json");
        using var request = ConnectorHttp.Request(method, new Uri(repository.ApiHost, endpoint), content, bearer: bearer, accept: null, headers: ConnectorHttp.GitHubHeaders);
        try { return await Client().SendAsync(request, cancellationToken).ConfigureAwait(false); }
        catch (HttpRequestException) { throw new GitHubUnavailableException(unavailableMessage); }
    }

    public async Task<string> SendWriteWithBearerAsync(
        GitHubRepository repository, string bearer, HttpMethod method, string endpoint,
        string? payloadJson, string deniedMessage, string unavailableMessage, CancellationToken cancellationToken)
    {
        using var response = await SendRawWriteAsync(repository, bearer, method, endpoint, payloadJson, unavailableMessage, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            throw new GitHubAccessDeniedException(deniedMessage);
        }

        if (!response.IsSuccessStatusCode) { throw new GitHubUnavailableException(unavailableMessage); }
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> SendWriteJsonAsync(
        GitHubRepository repository, GitHubWriteScope scope, HttpMethod method, string endpoint,
        string? payloadJson, string deniedMessage, string unavailableMessage, CancellationToken cancellationToken)
    {
        var bearer = await GetWriteBearerAsync(repository, scope, cancellationToken).ConfigureAwait(false);
        return await SendWriteWithBearerAsync(repository, bearer, method, endpoint, payloadJson, deniedMessage, unavailableMessage, cancellationToken).ConfigureAwait(false);
    }

    private static bool IsRateLimited(HttpResponseMessage response)
        => (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
                && remaining.Any(static r => string.Equals(r.Trim(), "0", StringComparison.Ordinal)))
            || response.Headers.RetryAfter is not null;

    public static string[] NormalizeUnique(string[]? values) => values is { Length: > 0 }
        ? values.Where(static v => !string.IsNullOrWhiteSpace(v)).Select(static v => v.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        : [];

    public static string Bounded(string? value, int maximum)
        => value is not null && value.Length <= maximum ? value : throw InvalidEvidence();

    public static bool IsSha(string value) => value.Length == 40 && value.All(char.IsAsciiHexDigit);
    public static string Sha(string? value) => value is { } text && IsSha(text) ? text : throw InvalidEvidence();
    public static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static GitHubUnavailableException InvalidEvidence() => new("GitHub returned incomplete or incompatible repository evidence.");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed reading GitHub pull request merge commit checks.")]
    public static partial void WarnMergeCommitChecksFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Optional GitHub read failed while {Operation}.")]
    public static partial void WarnOptionalReadFailed(ILogger logger, Exception exception, string operation);

    internal sealed record ApiPage<T>(T Body, bool HasNext);
}
