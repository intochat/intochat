using System.Diagnostics;
using System.Net;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigitalBrain.Tests.Unit.RuntimeHttp;

public sealed class OAuthCallbackAndDeviceFlowFacts
{
    private static CancellationToken Ct => OAuthTestKit.Ct;

    [Fact]
    public async Task CallbackRendersParameterizedProductNameRedactsActivityAndDeliversGrantViaNeuronProxies()
    {
        var clock = new FakeOAuthClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var handler = new ScriptedHandler();
        var carrier = new TestCallerCarrier();
        var edge = EdgeAuthority.CreateInternal(carrier);
        var inbound = new RecordingConnectionInbound();
        var directory = new FakeDirectoryPort(new Member { BrainId = "brain-1", AccountId = "acct-1", PrincipalId = "ada", DisplayName = "Ada", Role = MemberRole.Owner });
        using var provider = BuildCallbackProvider(clock, handler, carrier, edge, directory, inbound);
        var pipeline = BuildPipeline(provider);

        await AssertExpiredStateCallbackAsync(provider, pipeline);
        await AssertValidAndDeniedCallbacksAsync(provider, pipeline, edge, handler, directory, inbound);
    }

    private static ServiceProvider BuildCallbackProvider(
        FakeOAuthClock clock,
        ScriptedHandler handler,
        TestCallerCarrier carrier,
        EdgeAuthority edge,
        FakeDirectoryPort directory,
        RecordingConnectionInbound inbound)
    {
        var method = new OAuthMethod("oauth", "https://provider.test/auth", "https://provider.test/token", ["repo"], "forge-oauth");
        var connector = new ConnectorDefinition("forge", "Forge", ["oauth"], ["forge-oauth"]) { OAuthMethods = [method] };
        var integrations = new FakeIntegrationResolver(new Dictionary<string, FakeIntegrationHandle>(StringComparer.Ordinal) { ["forge-oauth"] = FakeIntegrationHandle.Ready("forge-oauth", "cid-1", "csec-1") });
        var services = new ServiceCollection();
        services.AddSingleton<IReadOnlyList<ConnectorDefinition>>([connector]);
        services.AddSingleton<IOAuthIntegrationResolver>(integrations);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IHttpClientFactory>(new StubHttpClientFactory(handler));
        services.AddSingleton(new ModulePriceListRegistry([]));
        services.AddSingleton(edge);
        services.AddSingleton<ICallerAmbient>(carrier);
        services.AddSingleton<IIdentityDirectoryPort>(directory);
        services.AddSingleton<INeuronProxies>(new SingleInboundProxies(inbound));
        services.AddSingleton<ILogger<OAuthCallback>>(NullLogger<OAuthCallback>.Instance);
        services.AddDigitalBrainOAuthConnections(o => { o.PublicOrigin = new Uri("https://acme.test"); o.ProductName = "Acme Workspace"; });
        return services.BuildServiceProvider();
    }

    private static RequestDelegate BuildPipeline(IServiceProvider provider)
    {
        var app = new ApplicationBuilder(provider);
        foreach (var surface in provider.GetServices<IHttpSurface>())
        {
            surface.Map(app);
        }
        return app.Build();
    }

    private static async Task AssertExpiredStateCallbackAsync(IServiceProvider provider, RequestDelegate pipeline)
    {
        var expiredContext = OAuthTestKit.CreateCallbackContext(provider, "/integrations/forge/oauth/callback", "?code=secret-code&state=missing");
        using (var activity = new Activity("oauth.test").Start())
        {
            activity.SetTag("url.query", "?code=secret-code&state=missing");
            await pipeline(expiredContext);
            Assert.Null(activity.GetTagItem("url.query"));
            Assert.Equal("/integrations/forge/oauth/callback", activity.GetTagItem("http.target"));
            Assert.Equal("https://acme.test/integrations/forge/oauth/callback", activity.GetTagItem("url.full"));
        }
        Assert.Equal(400, expiredContext.Response.StatusCode);
        Assert.Contains("Return to Acme Workspace and connect again.", await OAuthTestKit.ReadResponseBodyAsync(expiredContext), StringComparison.Ordinal);
    }

    private static async Task AssertValidAndDeniedCallbacksAsync(
        IServiceProvider provider,
        RequestDelegate pipeline,
        EdgeAuthority edge,
        ScriptedHandler handler,
        FakeDirectoryPort directory,
        RecordingConnectionInbound inbound)
    {
        var key = ConnectionKeys.For("brain-1", "forge", "main");
        var flow = provider.GetRequiredService<OAuthLoginFlow>();
        var state = await BeginLoginStateAsync(flow, edge, key, "org/repo");

        handler.Enqueue(HttpStatusCode.OK, """{"access_token":"tok-live","scope":"repo"}""");
        var okContext = OAuthTestKit.CreateCallbackContext(provider, "/integrations/forge/oauth/callback", $"?code=auth-code-99&state={state}");
        await pipeline(okContext);
        Assert.Equal(200, okContext.Response.StatusCode);
        Assert.Contains("Acme Workspace is continuing your request.", await OAuthTestKit.ReadResponseBodyAsync(okContext), StringComparison.Ordinal);
        Assert.Equal(("tok-live", "org/repo"), (inbound.LastGrant!.AccessToken, inbound.LastGrant.Target));

        directory.MemberToReturn = null;
        var state2 = await BeginLoginStateAsync(flow, edge, key, null);
        inbound.LastGrant = null;
        var deniedContext = OAuthTestKit.CreateCallbackContext(provider, "/integrations/forge/oauth/callback", $"?code=auth-code-100&state={state2}");
        await pipeline(deniedContext);
        Assert.Equal(400, deniedContext.Response.StatusCode);
        Assert.Null(inbound.LastGrant);
        Assert.Contains("Return to Acme Workspace and connect again.", await OAuthTestKit.ReadResponseBodyAsync(deniedContext), StringComparison.Ordinal);
    }

    private static async Task<string> BeginLoginStateAsync(OAuthLoginFlow flow, EdgeAuthority edge, string key, string? target)
    {
        using (edge.Enter(edge.Person("ada", "acct-1", new BrainId("brain-1"))))
        {
            var startUri = await flow.StartAsync(key, "oauth", target, Ct);
            return OAuthTestKit.ParseQuery(startUri.Query)["state"];
        }
    }

    [Fact]
    public async Task OAuthHttpProtocolEnforcesBodyCapTokenLimitsExpiresBoundsAndFailureMapping()
    {
        var clock = new FakeOAuthClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        using var oversizedContent = new StringContent(new string('a', OAuthHttpProtocol.MaxResponseBytes + 1), Encoding.UTF8, "application/json");
        var oversizedEx = await Assert.ThrowsAsync<OAuthTokenExchangeException>(() => OAuthHttpProtocol.ReadBodyAsync(oversizedContent, Ct));
        Assert.Equal(OAuthTokenFailure.InvalidResponse, oversizedEx.Failure);

        Assert.Equal(OAuthTokenFailure.InvalidResponse, Assert.Throws<OAuthTokenExchangeException>(() => OAuthHttpProtocol.ParseJsonObject("[1,2,3]")).Failure);
        Assert.Equal(OAuthTokenFailure.InvalidResponse, Assert.Throws<OAuthTokenExchangeException>(() => OAuthHttpProtocol.ParseJsonObject("{not-json")).Failure);

        AssertGrantValidation(clock);

        var failingFactory = new StubHttpClientFactory(new ThrowingHandler());
        var netEx = await Assert.ThrowsAsync<OAuthTokenExchangeException>(() =>
            OAuthHttpProtocol.PostFormAsync(failingFactory, "Test.OAuth", new Uri("https://provider.test/token"), new Dictionary<string, string>(StringComparer.Ordinal) { ["grant_type"] = "refresh_token" }, clock, ct: Ct));
        Assert.Equal(OAuthTokenFailure.Unavailable, netEx.Failure);
    }

    private static void AssertGrantValidation(FakeOAuthClock clock)
    {
        using (var validDoc = OAuthHttpProtocol.ParseJsonObject("""{"access_token":"tok-1","refresh_token":"ref-1","expires_in":1800,"scope":"repo read:user"}"""))
        {
            var grant = OAuthHttpProtocol.ParseTokenGrant(validDoc.RootElement, validDoc.RootElement.GetRawText(), "device", ["repo"], "org/repo", clock);
            Assert.Equal(("tok-1", "ref-1", clock.GetUtcNow().AddSeconds(1800), "repo read:user", "org/repo"), (grant.AccessToken, grant.RefreshToken, grant.ExpiresAt, grant.Scopes, grant.Target));
        }

        using (var boundsDoc = OAuthHttpProtocol.ParseJsonObject("""{"access_token":"tok-2","expires_in":999999999}"""))
        {
            var grant = OAuthHttpProtocol.ParseTokenGrant(boundsDoc.RootElement, boundsDoc.RootElement.GetRawText(), "device", ["repo", "gist"], null, clock);
            Assert.Null(grant.ExpiresAt);
            Assert.Equal("repo gist", grant.Scopes);
        }

        AssertInvalidGrant($$"""{"access_token":"{{new string('x', OAuthHttpProtocol.MaxTokenLength + 1)}}"}""", clock);
        AssertInvalidGrant("""{"access_token":"tok-ok","refresh_token":"bad refresh"}""", clock);
        AssertInvalidGrant("""{"access_token":"tok-ok","scope":"repo\nadmin"}""", clock);
    }

    private static void AssertInvalidGrant(string json, FakeOAuthClock clock)
    {
        using var doc = OAuthHttpProtocol.ParseJsonObject(json);
        var ex = Assert.Throws<OAuthTokenExchangeException>(() => OAuthHttpProtocol.ParseTokenGrant(doc.RootElement, "{}", "device", [], null, clock));
        Assert.Equal(OAuthTokenFailure.InvalidResponse, ex.Failure);
    }

    [Fact]
    public async Task DeviceFlowViaAddDigitalBrainOAuthConnectionsCompletesRfc8628AndEnforcesAuthorizationGate()
    {
        var clock = new FakeOAuthClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var handler = new ScriptedHandler();
        var clientFactory = new StubHttpClientFactory(handler);
        var inbound = new RecordingConnectionInbound();
        var gate = new ToggleAuthorizationGate();
        using var provider = BuildDeviceFlowProvider(clock, clientFactory, inbound, gate);
        var flow = provider.GetRequiredService<IOAuthDeviceFlow>();
        var brain = new BrainId("brain-1");
        var key = ConnectionKeys.For(brain.Value, "forge", "main");

        gate.Deny = true;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => flow.StartAsync(brain, key, "device", ct: Ct));
        gate.Deny = false;

        handler.Enqueue(HttpStatusCode.OK, """{"device_code":"dc-fw-1","user_code":"FW-1234","verification_uri":"https://provider.test/device","expires_in":300,"interval":5}""");
        var started = await flow.StartAsync(brain, key, "device", target: "org/repo", ct: Ct);
        Assert.Equal("FW-1234", started.UserCode);
        Assert.Contains("Acme.Custom.OAuthDevice", clientFactory.RequestedNames);

        handler.Enqueue(HttpStatusCode.OK, """{"access_token":"tok-device-1","scope":"repo","expires_in":3600}""");
        var polled = await flow.PollOnceAsync(brain, started.FlowId, "main", Ct);
        Assert.Equal((OAuthDevicePollStatus.Connected, "tok-device-1", "org/repo"), (polled.Status, inbound.LastGrant!.AccessToken, inbound.LastGrant.Target));
    }

    private static ServiceProvider BuildDeviceFlowProvider(
        FakeOAuthClock clock,
        StubHttpClientFactory clientFactory,
        RecordingConnectionInbound inbound,
        ToggleAuthorizationGate gate)
    {
        var connector = new ConnectorDefinition("forge", "Forge", ["device"], [])
        {
            OptionalIntegrations = ["forge-oauth"],
            DeviceMethods = [new OAuthDeviceMethod("device", "https://provider.test/login/device/code", "https://provider.test/login/oauth/access_token", ["repo"], DefaultClientId: "default-pub", IntegrationId: "forge-oauth")],
        };
        var integrations = new FakeIntegrationResolver(new Dictionary<string, FakeIntegrationHandle>(StringComparer.Ordinal) { ["forge-oauth"] = FakeIntegrationHandle.Partial("forge-oauth", "partial-client-id") });
        var services = new ServiceCollection();
        services.AddSingleton<IReadOnlyList<ConnectorDefinition>>([connector]);
        services.AddSingleton<IOAuthIntegrationResolver>(integrations);
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IHttpClientFactory>(clientFactory);
        services.AddSingleton<INeuronProxies>(new SingleInboundProxies(inbound));
        services.AddSingleton<IOAuthDeviceAuthorizationGate>(gate);
        services.AddSingleton<ILogger<OAuthDeviceFlow>>(NullLogger<OAuthDeviceFlow>.Instance);
        services.AddDigitalBrainOAuthConnections(o => { o.DeviceHttpClientName = "Acme.Custom.OAuthDevice"; });
        return services.BuildServiceProvider();
    }
}
