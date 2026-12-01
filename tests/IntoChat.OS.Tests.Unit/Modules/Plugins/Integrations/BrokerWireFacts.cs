using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using IntoChat.OS.Modules.Integrations;

namespace IntoChat.OS.Modules.Integrations.Tests.Unit;

// The brain<->cloud broker contract is declared once, in IIntegrationCloudBroker.cs, and the cloud serves it with these records. The
// golden strings are the cloud's own output (its IntegrationWireFacts and its serializer), so every record writes them byte for byte
// and reads them back to the same bytes. A change here is a wire change for every linked desktop.
public sealed class BrokerWireFacts
{
    private static readonly DateTimeOffset At = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TheRoutesAreTheClouds()
    {
        Assert.Equal("/integrations/v1", BrokerRoutes.Prefix);
        Assert.Equal("/integrations/v1/github/hooks", BrokerRoutes.GitHubHooks);
        Assert.Equal("/integrations/v1/github/hooks?installationId=42", BrokerRoutes.GitHubHooksFor(42));
        Assert.Equal("/integrations/v1/github/catch-up", BrokerRoutes.GitHubCatchUp);
        Assert.Equal("/integrations/v1/github/installation-token", BrokerRoutes.InstallationToken);
        Assert.Equal("/integrations/v1/github/token/refresh", BrokerRoutes.TokenRefresh("github"));
        Assert.Equal("/integrations/v1/linear/token/refresh", BrokerRoutes.TokenRefresh("linear"));
        Assert.Equal("/integrations/v1/linear/token/revoke", BrokerRoutes.TokenRevoke("linear"));
        Assert.Equal("/integrations/v1/linear/oauth/start", BrokerRoutes.OAuthStart("linear"));
        Assert.Equal("/integrations/v1/linear/oauth/complete", BrokerRoutes.OAuthComplete("linear"));
        Assert.Equal("integrations.hooks", BrokerRoutes.HooksOperation);
        Assert.Equal("pending", BrokerOAuthPending.Waiting);
        Assert.True(BrokerTokenTypeHints.IsKnown("access_token"));
        Assert.True(BrokerTokenTypeHints.IsKnown("refresh_token"));
        Assert.False(BrokerTokenTypeHints.IsKnown("id_token"));
        Assert.False(BrokerTokenTypeHints.IsKnown(null));
    }

    [Fact]
    public void EveryRecordWritesAndReadsTheCloudsGoldenJson()
    {
        Golden("""{"installationId":42,"hookUrl":"https://a.trycloudflare.com/hooks/github/h1","accessToken":"ghu_x","repositoryIds":[10]}""",
            new GitHubHookRegistration(42, "https://a.trycloudflare.com/hooks/github/h1", "ghu_x", [10]), BrokerJson.Default.GitHubHookRegistration);
        Golden("""{"installationId":42,"hookUrl":"https://a.trycloudflare.com/hooks/github/h1","repositoryIds":[10]}""",
            new GitHubHookRegistered(42, "https://a.trycloudflare.com/hooks/github/h1", [10]), BrokerJson.Default.GitHubHookRegistered);
        Golden("""{"installationId":42,"since":"2026-11-30T12:00:00+00:00"}""", new GitHubCatchUpRequest(42, At), BrokerJson.Default.GitHubCatchUpRequest);
        Golden("""{"redelivered":3}""", new GitHubCatchUp(3), BrokerJson.Default.GitHubCatchUp);
        Golden("""{"token":"lin_x","tokenTypeHint":"refresh_token"}""",
            new BrokerTokenRevokeRequest("lin_x", BrokerTokenTypeHints.RefreshToken), BrokerJson.Default.BrokerTokenRevokeRequest);
        Golden("""{"revoked":false}""", new BrokerTokenRevoked(false), BrokerJson.Default.BrokerTokenRevoked);
        Golden("""{"revoked":true}""", new BrokerTokenRevoked(true), BrokerJson.Default.BrokerTokenRevoked);
        Golden("""{"error":"not_grant_owner"}""", new BrokerError(BrokerRoutes.NotGrantOwner), BrokerJson.Default.BrokerError);
        Golden("""{"error":"x","description":"y"}""", new BrokerError("x", "y"), BrokerJson.Default.BrokerError);
        Golden("""{"refreshToken":"r1"}""", new BrokerTokenRefreshRequest("r1"), BrokerJson.Default.BrokerTokenRefreshRequest);
        Golden("""{"accessToken":"a1","tokenType":"bearer","expiresIn":28800,"refreshToken":"r2","refreshTokenExpiresIn":15897600,"scope":"repo"}""",
            new BrokerTokens("a1", "bearer", 28800, "r2", 15897600, "repo"), BrokerJson.Default.BrokerTokens);
        Golden("""{"accessToken":"a1","tokenType":"Bearer","expiresIn":null,"refreshToken":null,"refreshTokenExpiresIn":null,"scope":null}""",
            new BrokerTokens("a1", "Bearer"), BrokerJson.Default.BrokerTokens);
        Golden("""{"installationId":42,"accessToken":"ghu_x","repositoryIds":[10]}""",
            new BrokerInstallationTokenRequest(42, [10]) { AccessToken = "ghu_x" }, BrokerJson.Default.BrokerInstallationTokenRequest);
        Golden("""{"token":"ghs_x","expiresAt":"2026-11-30T13:00:00+00:00","repositoryIds":[10],"permissions":{"issues":"write","metadata":"read"}}""",
            new BrokerInstallationToken("ghs_x", At.AddHours(1), [10]) { Permissions = new() { ["issues"] = "write", ["metadata"] = "read" } },
            BrokerJson.Default.BrokerInstallationToken);
        Golden("""{"codeChallenge":"c1","codeChallengeMethod":"S256","scopes":["read","write"]}""",
            new BrokerOAuthStartRequest("c1", Scopes: ["read", "write"]), BrokerJson.Default.BrokerOAuthStartRequest);
        Golden("""{"state":"s1","authorizeUrl":"https://linear.app/oauth/authorize?state=s1","expiresAt":"2026-11-30T12:00:00+00:00"}""",
            new BrokerOAuthStart("s1", "https://linear.app/oauth/authorize?state=s1", At), BrokerJson.Default.BrokerOAuthStart);
        Golden("""{"state":"s1","codeVerifier":"v1"}""", new BrokerOAuthCompleteRequest("s1", "v1"), BrokerJson.Default.BrokerOAuthCompleteRequest);
        Golden("""{"status":"pending"}""", new BrokerOAuthPending(BrokerOAuthPending.Waiting), BrokerJson.Default.BrokerOAuthPending);
    }

    // The cloud-only fields are additive: what the desktop already sends is unchanged.
    [Fact]
    public void TheDesktopsExistingRequestsAreUnchanged()
    {
        Golden("""{"installationId":42,"repositoryIds":[10]}""", new BrokerInstallationTokenRequest(42, [10]), BrokerJson.Default.BrokerInstallationTokenRequest);
        Golden("""{"installationId":42}""", new BrokerInstallationTokenRequest(42), BrokerJson.Default.BrokerInstallationTokenRequest);
        Golden("""{"installationId":42,"hookUrl":"https://a.trycloudflare.com/hooks/github/h1","accessToken":"ghu_x"}""",
            new GitHubHookRegistration(42, "https://a.trycloudflare.com/hooks/github/h1", "ghu_x"), BrokerJson.Default.GitHubHookRegistration);
        Golden("""{"codeChallenge":"c1","codeChallengeMethod":"S256"}""", new BrokerOAuthStartRequest("c1"), BrokerJson.Default.BrokerOAuthStartRequest);
        Golden("""{"token":"ghs_x","expiresAt":"2026-11-30T13:00:00+00:00","repositoryIds":[10]}""",
            new BrokerInstallationToken("ghs_x", At.AddHours(1), [10]), BrokerJson.Default.BrokerInstallationToken);
    }

    private static void Golden<T>(string golden, T value, JsonTypeInfo<T> json)
        where T : class
    {
        Assert.Equal(golden, JsonSerializer.Serialize(value, json));
        Assert.Equal(golden, JsonSerializer.Serialize(Assert.IsType<T>(JsonSerializer.Deserialize(golden, json)), json));
    }
}
