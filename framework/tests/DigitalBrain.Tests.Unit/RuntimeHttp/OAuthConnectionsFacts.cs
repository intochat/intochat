using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Tests.Unit.RuntimeHttp;

public sealed class OAuthConnectionsFacts
{
    private static CancellationToken Ct => OAuthTestKit.Ct;

    [Fact]
    public async Task LoginPageSetsPrivateHeadersAndHtmlEncodesContent()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await LoginPage.WriteAsync(context, "Hello <script>", "Return to Acme & Co.", 400);

        Assert.Equal(400, context.Response.StatusCode);
        Assert.Equal("text/html; charset=utf-8", context.Response.ContentType);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"].ToString());
        Assert.Contains("frame-ancestors 'none'", context.Response.Headers.ContentSecurityPolicy.ToString(), StringComparison.Ordinal);

        var html = await OAuthTestKit.ReadResponseBodyAsync(context);
        Assert.DoesNotContain("<script>", html, StringComparison.Ordinal);
        Assert.Contains("Hello &lt;script&gt;", html, StringComparison.Ordinal);
        Assert.Contains("Return to Acme &amp; Co.", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("public-partial", true, true, null)]
    [InlineData("ready-no-secret", true, true, null)]
    [InlineData("confidential", true, true, "s")]
    [InlineData("ready-no-secret", false, false, null)]
    [InlineData("public-partial", false, false, null)]
    [InlineData("confidential", false, true, "s")]
    public async Task PublicClientNeedsNoSecretButAConfidentialClientIsRefusedWithoutOne(string integration, bool publicClient, bool exchanges, string? sentSecret)
    {
        var method = new OAuthMethod("oauth", "https://auth.test/authorize", "https://auth.test/token", [], integration) { PublicClient = publicClient };
        var connector = new ConnectorDefinition("forge", "Forge", ["oauth"], []) { OptionalIntegrations = [integration], OAuthMethods = [method] };
        var handler = new ScriptedHandler();
        handler.Enqueue(HttpStatusCode.OK, """{"access_token":"at","token_type":"bearer","expires_in":3600}""");
        var edge = EdgeAuthority.CreateInternal(new TestCallerCarrier());
        var exchange = OAuthTestKit.CreateExchange([connector], BuildPublicClientResolver(), Options.Create(new OAuthConnectionsOptions()), TimeProvider.System, new StubHttpClientFactory(handler), edge);

        using (edge.Enter(edge.Person("ada", "acct-1", new BrainId("brain-1"))))
        {
            var attempt = exchange.ExchangeCodeAsync(ConnectionKeys.For("brain-1", "forge", "main"), "oauth", "code", "verifier", "https://acme.test/cb", null, Ct);
            if (!exchanges) { await Assert.ThrowsAsync<InvalidOperationException>(() => attempt); Assert.Empty(handler.Forms); return; }
            Assert.Equal("at", (await attempt).AccessToken);
        }

        AssertSentForm(Assert.Single(handler.Forms), sentSecret);
    }

    private static FakeIntegrationResolver BuildPublicClientResolver() =>
        new(new Dictionary<string, FakeIntegrationHandle>(StringComparer.Ordinal)
        {
            ["public-partial"] = FakeIntegrationHandle.Partial("public-partial", "c"),
            ["ready-no-secret"] = new("ready-no-secret", IntegrationStatus.Ready, new Dictionary<string, string>(StringComparer.Ordinal) { ["ClientId"] = "c" }),
            ["confidential"] = FakeIntegrationHandle.Ready("confidential", "c", "s"),
        });

    private static void AssertSentForm(string form, string? sentSecret)
    {
        Assert.Contains("client_id=c", form, StringComparison.Ordinal);
        Assert.Contains("code_verifier=verifier", form, StringComparison.Ordinal);
        if (sentSecret is null) { Assert.DoesNotContain("client_secret", form, StringComparison.Ordinal); }
        else { Assert.Contains($"client_secret={sentSecret}", form, StringComparison.Ordinal); }
    }

    [Fact]
    public void LoginFlowUsesParameterizedConfigHintWhenOriginMissingAndFallsBackToHttpRequest()
    {
        var options = Options.Create(new OAuthConnectionsOptions { ConfigHint = "Acme:Connections:PublicOrigin" });
        var carrier = new TestCallerCarrier();
        var edge = EdgeAuthority.CreateInternal(carrier);
        var exchange = OAuthTestKit.CreateExchange([], new FakeIntegrationResolver([]), options, TimeProvider.System, new StubHttpClientFactory(new ScriptedHandler()), edge);
        var flow = new OAuthLoginFlow(new OAuthLoginRequests(options, TimeProvider.System), exchange, options, carrier);

        var error = Assert.Throws<InvalidOperationException>(() => flow.CallbackUri("forge"));
        Assert.Contains("Acme:Connections:PublicOrigin", error.Message, StringComparison.Ordinal);

        var http = new DefaultHttpContext();
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("app.acme.test", 8443);
        Assert.Equal("https://app.acme.test:8443/integrations/forge/oauth/callback", flow.CallbackUri("forge", http.Request).AbsoluteUri);
    }

    [Fact]
    public async Task LoginFlowGeneratesPkceChallengeAndEnforcesRequestCapacityAndExpiry()
    {
        var clock = new FakeOAuthClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new OAuthConnectionsOptions { PublicOrigin = new Uri("https://acme.test"), PendingLoginCapacity = 1, LoginLifetime = TimeSpan.FromMinutes(5) });
        var method = new OAuthMethod("oauth", "https://provider.test/authorize", "https://provider.test/token", ["read:repo", "read:user"], "forge-oauth")
        {
            AuthorizationParameters = new Dictionary<string, string>(StringComparer.Ordinal) { ["access_type"] = "offline" },
        };
        var connector = new ConnectorDefinition("forge", "Forge", ["oauth"], ["forge-oauth"]) { OAuthMethods = [method] };
        var integrations = new FakeIntegrationResolver(new Dictionary<string, FakeIntegrationHandle>(StringComparer.Ordinal) { ["forge-oauth"] = FakeIntegrationHandle.Ready("forge-oauth", "cid-123", "csec-456") });
        var carrier = new TestCallerCarrier();
        var edge = EdgeAuthority.CreateInternal(carrier);
        var requests = new OAuthLoginRequests(options, clock);
        var flow = new OAuthLoginFlow(requests, OAuthTestKit.CreateExchange([connector], integrations, options, clock, new StubHttpClientFactory(new ScriptedHandler()), edge), options, carrier);
        var key = ConnectionKeys.For("brain-1", "forge", "main");

        using (edge.Enter(edge.Person("ada", "acct-1", new BrainId("brain-1"))))
        {
            await AssertPkceStartAndExpiryAsync(flow, requests, clock, key);
        }
    }

    private static async Task AssertPkceStartAndExpiryAsync(OAuthLoginFlow flow, OAuthLoginRequests requests, FakeOAuthClock clock, string key)
    {
        var url = await flow.StartAsync(key, "oauth", "org/repo", Ct);
        Assert.Equal("https://provider.test/authorize", url.GetLeftPart(UriPartial.Path));

        var query = OAuthTestKit.ParseQuery(url.Query);
        Assert.Equal(("code", "cid-123", "https://acme.test/integrations/forge/oauth/callback", "read:repo read:user", "offline", "S256"), (query["response_type"], query["client_id"], query["redirect_uri"], query["scope"], query["access_type"], query["code_challenge_method"]));
        Assert.False(string.IsNullOrWhiteSpace(query["state"]));

        await Assert.ThrowsAsync<InvalidOperationException>(() => flow.StartAsync(key, "oauth", null, Ct));
        Assert.True(requests.TryClaim(query["state"], out var pending));
        Assert.Equal((key, "ada", "brain-1", "org/repo"), (pending.ConnectionKey, pending.OwnerPrincipal, pending.OwnerBrain, pending.Target));

        var expectedChallenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(pending.CodeVerifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.Equal(expectedChallenge, query["code_challenge"]);
        Assert.False(requests.TryClaim(query["state"], out _));

        var (expiredState, _) = requests.Begin(key, "oauth", null, "ada", "brain-1");
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.False(requests.TryClaim(expiredState, out _));
    }

    [Fact]
    public async Task TokenExchangeUsesConfiguredHttpClientNameAndMapsProviderResponses()
    {
        var clock = new FakeOAuthClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new OAuthConnectionsOptions { HttpClientName = "Acme.Custom.OAuth", TokenEndpoints = new Dictionary<string, string>(StringComparer.Ordinal) { ["forge"] = "https://stub.provider.test/oauth/token" } });
        var method = new OAuthMethod("oauth", "https://provider.test/auth", "https://provider.test/token", ["repo"], "forge-oauth");
        var connector = new ConnectorDefinition("forge", "Forge", ["oauth"], ["forge-oauth"]) { OAuthMethods = [method] };
        var integrations = new FakeIntegrationResolver(new Dictionary<string, FakeIntegrationHandle>(StringComparer.Ordinal) { ["forge-oauth"] = FakeIntegrationHandle.Ready("forge-oauth", "cid-1", "csec-1") });
        var handler = new ScriptedHandler();
        var clientFactory = new StubHttpClientFactory(handler);
        var carrier = new TestCallerCarrier();
        var edge = EdgeAuthority.CreateInternal(carrier);
        var exchange = OAuthTestKit.CreateExchange([connector], integrations, options, clock, clientFactory, edge);
        var key = ConnectionKeys.For("brain-1", "forge", "main");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => exchange.ExchangeCodeAsync(key, "oauth", "code-1", "verifier-1", "https://acme.test/cb", null, Ct));
        using (edge.Enter(edge.Person("ada", "acct-1", new BrainId("brain-2"))))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => exchange.ExchangeCodeAsync(key, "oauth", "code-1", "verifier-1", "https://acme.test/cb", null, Ct));
        }

        using (edge.Enter(edge.Person("ada", "acct-1", new BrainId("brain-1"))))
        {
            await AssertExchangeAndErrorMappingAsync(exchange, handler, clientFactory, clock, key);
        }
    }

    private static async Task AssertExchangeAndErrorMappingAsync(OAuthTokenExchange exchange, ScriptedHandler handler, StubHttpClientFactory clientFactory, FakeOAuthClock clock, string key)
    {
        handler.Enqueue(HttpStatusCode.OK, """{"access_token":"tok-abc","refresh_token":"ref-xyz","expires_in":3600,"scope":"repo read:user"}""");
        var grant = await exchange.ExchangeCodeAsync(key, "oauth", "code-1", "verifier-1", "https://acme.test/cb", "org/repo", Ct);
        Assert.Equal("Acme.Custom.OAuth", clientFactory.RequestedNames.Single());
        Assert.Equal("https://stub.provider.test/oauth/token", handler.RequestedUris.Single().AbsoluteUri);
        Assert.Equal(("tok-abc", "ref-xyz", clock.GetUtcNow().AddSeconds(3600), "repo read:user", "org/repo"), (grant.AccessToken, grant.RefreshToken, grant.ExpiresAt, grant.Scopes, grant.Target));

        handler.Enqueue(HttpStatusCode.BadRequest, """{"error":"invalid_grant"}""");
        var reconsent = await Assert.ThrowsAsync<OAuthTokenExchangeException>(() => exchange.RefreshAsync(key, "oauth", "ref-xyz", Ct));
        Assert.Equal(OAuthTokenFailure.ReconsentRequired, reconsent.Failure);

        handler.Enqueue(HttpStatusCode.OK, """{"access_token":"bad\ntoken"}""");
        var invalid = await Assert.ThrowsAsync<OAuthTokenExchangeException>(() => exchange.RefreshAsync(key, "oauth", "ref-xyz", Ct));
        Assert.Equal(OAuthTokenFailure.InvalidResponse, invalid.Failure);
    }
}
