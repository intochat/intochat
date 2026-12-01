using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Modules.Integrations;

// The desktop's door to IntoChat Cloud's integrations broker. Every call is signed with the machine's device link, so a broker
// exists only on a linked desktop; a hosted kernel holds the app secrets itself. Webhooks never travel through the broker: they
// reach the brain's own hooks route (POST /hooks/{connector}/{hook}), either straight from the service or, for IntoChat's shared
// GitHub App, forwarded by the cloud with a service assertion. The broker only records where the shared App's deliveries go.
public interface IIntegrationCloudBroker
{
    // False when this kernel has no cloud link: callers refresh with the host's own client secret and register hooks directly.
    ValueTask<bool> IsAvailableAsync(CancellationToken ct = default);

    // service is "github" or "linear". A refused refresh is an HttpRequestException with status 400.
    Task<BrokerTokens> RefreshTokenAsync(string service, string refreshToken, CancellationToken ct = default);

    // Revokes one token of a grant the cloud brokered, authenticated as the OAuth client whose secret only the cloud holds (RFC
    // 7009). An HttpRequestException means not revoked yet, like BrokerRevocation.NotRevoked.
    Task<BrokerRevocation> RevokeTokenAsync(string service, BrokerTokenRevokeRequest request, CancellationToken ct = default);

    // An app installation token narrowed to the connection's repositories: how a desktop writes as the app's bot.
    Task<BrokerInstallationToken> InstallationTokenAsync(BrokerInstallationTokenRequest request, CancellationToken ct = default);

    // The cloud-brokered OAuth sign-in (PKCE S256). Complete answers null while the browser has not come back.
    Task<BrokerOAuthStart> StartOAuthAsync(string service, BrokerOAuthStartRequest request, CancellationToken ct = default);

    Task<BrokerTokens?> CompleteOAuthAsync(string service, BrokerOAuthCompleteRequest request, CancellationToken ct = default);

    // Where the shared GitHub App's deliveries for one installation go: one registration per (brain, installation), replaced by
    // the next PUT (how a changed tunnel URL is refreshed). The access token proves the person reaches the repositories; the
    // answer is the repositories the cloud verified. 403 repository_not_accessible is an HttpRequestException with its status.
    Task<GitHubHookRegistered> RegisterGitHubHookAsync(GitHubHookRegistration registration, CancellationToken ct = default);

    // False when nothing was registered for the installation.
    Task<bool> UnregisterGitHubHookAsync(long installationId, CancellationToken ct = default);

    // One-shot catch-up after a start or reconnect: the cloud redelivers the installation's deliveries since then (clamped to
    // the last three days) through the usual forward. Answers how many it redelivered.
    Task<int> CatchUpGitHubAsync(long installationId, DateTimeOffset since, CancellationToken ct = default);
}

// The broker routes on IntoChat Cloud (v1). This file is the single declaration of the brain<->cloud broker contract: the cloud
// serves these routes with these records (BrokerWireFacts pins their JSON).
public static class BrokerRoutes
{
    public const string Prefix = "/integrations/v1";

    public const string InstallationToken = Prefix + "/github/installation-token";

    // PUT GitHubHookRegistration (200 GitHubHookRegistered); DELETE GitHubHooksFor(installationId) (204, or 404 when nothing is
    // registered).
    public const string GitHubHooks = Prefix + "/github/hooks";

    // POST GitHubCatchUpRequest, answered 202 GitHubCatchUp.
    public const string GitHubCatchUp = Prefix + "/github/catch-up";

    // The ServiceAssertion operation an OS install signs when it calls the hook routes for one of its cloud brains.
    public const string HooksOperation = "integrations.hooks";

    public static string GitHubHooksFor(long installationId)
        => GitHubHooks + "?installationId=" + installationId.ToString(CultureInfo.InvariantCulture);

    public static string TokenRefresh(string service) => $"{Prefix}/{service}/token/refresh";

    // POST BrokerTokenRevokeRequest: 200 BrokerTokenRevoked; 403 {"error":"not_grant_owner"} when the cloud holds no binding of the
    // token to this brain (cloud#88); any other answer means it was not revoked yet.
    public static string TokenRevoke(string service) => $"{Prefix}/{service}/token/revoke";

    public const string NotGrantOwner = "not_grant_owner";

    public static string OAuthStart(string service) => $"{Prefix}/{service}/oauth/start";

    // 200 BrokerTokens, or 202 BrokerOAuthPending while the browser has not come back.
    public static string OAuthComplete(string service) => $"{Prefix}/{service}/oauth/complete";
}

// A broker refusal. Description is left out when there is none, so a refusal is exactly {"error":"<code>"}: the desktop matches
// whole bodies (403 {"error":"not_grant_owner"} is its terminal "revoke manually" state).
public sealed record BrokerError(string Error, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null);

public sealed record BrokerTokenRefreshRequest(string RefreshToken);

// TokenTypeHint is one of BrokerTokenTypeHints.
public sealed record BrokerTokenRevokeRequest(string Token, string TokenTypeHint);

public static class BrokerTokenTypeHints
{
    public const string RefreshToken = "refresh_token";
    public const string AccessToken = "access_token";

    public static bool IsKnown(string? hint) => hint is RefreshToken or AccessToken;
}

// Revoked is true when the service answered 200, or its answer for a token it no longer holds.
public sealed record BrokerTokenRevoked(bool Revoked);

// Revoked: the service revoked the token or no longer holds it. NotRevoked: not yet, try again. NotGrantOwner: the cloud holds no
// binding of the token to this brain (issued before cloud#88, or unused for 180 days), so it will never revoke it; the person revokes
// it in the service.
public enum BrokerRevocation { Revoked, NotRevoked, NotGrantOwner }

// A token pair from the broker; the connection seals it at once.
public sealed record BrokerTokens(
    string AccessToken,
    string? TokenType = null,
    long? ExpiresIn = null,
    string? RefreshToken = null,
    long? RefreshTokenExpiresIn = null,
    string? Scope = null);

// AccessToken: the person's current GitHub user token, which the cloud re-checks their access with before minting (it never
// stores it). It precedes repositoryIds on the wire.
public sealed record BrokerInstallationTokenRequest(
    long InstallationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull), JsonPropertyOrder(1)] long[]? RepositoryIds = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AccessToken { get; init; }
}

// Permissions: what the token carries; write levels only when the person can write to every repository it names.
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

// The 202 body of OAuthComplete while the browser has not come back.
public sealed record BrokerOAuthPending(string Status)
{
    public const string Waiting = "pending";
}

// hookUrl is absolute https with the path /hooks/github/{hook}; the cloud refuses loopback, private and link-local targets.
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
