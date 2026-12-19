using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Integrations;

public interface IIntegrationCloudBroker
{
    ValueTask<bool> IsAvailableAsync(CancellationToken ct = default);
    Task<BrokerTokens> RefreshTokenAsync(string service, string refreshToken, CancellationToken ct = default);
    Task<BrokerRevocation> RevokeTokenAsync(string service, BrokerTokenRevokeRequest request, CancellationToken ct = default);
    Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default);
    Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default);
    Task<BrokerTokens?> CompleteOAuthAsync(string service, BrokerOAuthCompleteRequest request, CancellationToken ct = default);
    Task<GitHubHookRegistered> RegisterGitHubHookAsync(GitHubHookRegistration registration, CancellationToken ct = default);
    Task<bool> UnregisterGitHubHookAsync(long installationId, CancellationToken ct = default);
    Task<int> CatchUpGitHubAsync(long installationId, DateTimeOffset since, CancellationToken ct = default);
}

public static class BrokerRoutes
{
    public const string Prefix = "/integrations/v1";
    public const string InstallationToken = Prefix + "/github/installation-token";
    public const string GitHubHooks = Prefix + "/github/hooks";
    public const string GitHubCatchUp = Prefix + "/github/catch-up";
    public const string HooksOperation = "integrations.hooks";
    public const string NotGrantOwner = "not_grant_owner";

    public static string GitHubHooksFor(long installationId)
        => GitHubHooks + "?installationId=" + installationId.ToString(CultureInfo.InvariantCulture);

    public static string TokenRefresh(string service) => $"{Prefix}/{service}/token/refresh";
    public static string TokenRevoke(string service) => $"{Prefix}/{service}/token/revoke";
    public static string OAuthStart(string service) => $"{Prefix}/{service}/oauth/start";
    public static string OAuthComplete(string service) => $"{Prefix}/{service}/oauth/complete";
}

public sealed record BrokerError(string Error, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

public sealed record BrokerTokenRefreshRequest(string RefreshToken);

public sealed record BrokerTokenRevokeRequest(string Token, string TokenTypeHint);

public static class BrokerTokenTypeHints
{
    public const string RefreshToken = "refresh_token";
    public const string AccessToken = "access_token";

    public static bool IsKnown(string? hint) => hint is RefreshToken or AccessToken;
}

public sealed record BrokerTokenRevoked(bool Revoked);

public enum BrokerRevocation { Revoked, NotRevoked, NotGrantOwner }

public sealed record BrokerTokens(
    string AccessToken,
    string? TokenType = null,
    long? ExpiresIn = null,
    string? RefreshToken = null,
    long? RefreshTokenExpiresIn = null,
    string? Scope = null);

public sealed record BrokerInstallationTokenRequest(
    long InstallationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonPropertyOrder(1)] long[]? RepositoryIds = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessToken { get; init; }
}

public sealed record BrokerInstallationToken(string Token, DateTimeOffset ExpiresAt, long[]? RepositoryIds = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string>? Permissions { get; init; }
}

public sealed record BrokerOAuthStartRequest(
    string CodeChallenge,
    string CodeChallengeMethod = "S256",
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Scopes = null);

public sealed record BrokerOAuthStart(string State, string AuthorizeUrl, DateTimeOffset ExpiresAt);

public sealed record BrokerOAuthCompleteRequest(string State, string CodeVerifier);

public sealed record BrokerOAuthPending(string Status)
{
    public const string Waiting = "pending";
}

public sealed record GitHubHookRegistration(
    long InstallationId,
    string HookUrl,
    string AccessToken,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long[]? RepositoryIds = null);

public sealed record GitHubHookRegistered(long InstallationId, string HookUrl, long[] RepositoryIds);

public sealed record GitHubCatchUpRequest(long InstallationId, DateTimeOffset Since);

public sealed record GitHubCatchUp(int Redelivered);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BrokerError))]
[JsonSerializable(typeof(BrokerTokenRefreshRequest))]
[JsonSerializable(typeof(BrokerTokenRevokeRequest))]
[JsonSerializable(typeof(BrokerTokenRevoked))]
[JsonSerializable(typeof(BrokerTokens))]
[JsonSerializable(typeof(BrokerInstallationTokenRequest))]
[JsonSerializable(typeof(BrokerInstallationToken))]
[JsonSerializable(typeof(BrokerOAuthStartRequest))]
[JsonSerializable(typeof(BrokerOAuthStart))]
[JsonSerializable(typeof(BrokerOAuthCompleteRequest))]
[JsonSerializable(typeof(BrokerOAuthPending))]
[JsonSerializable(typeof(GitHubHookRegistration))]
[JsonSerializable(typeof(GitHubHookRegistered))]
[JsonSerializable(typeof(GitHubCatchUpRequest))]
[JsonSerializable(typeof(GitHubCatchUp))]
public sealed partial class BrokerJson : JsonSerializerContext;
