using DigitalBrain;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Compute;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Connections.OAuth;
using IntoChat.OS.Authority.Identity;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using IntoChat.OS.Modules.Identity;
using IntoChat.OS.Modules.Identity.Connections;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Secrets;

namespace IntoChat.OS.Authority;

public sealed class IntegrationsAndZeroTokenFacts
{
    [Fact]
    public void OAuthCallbackUriAndRoutingUseUnifiedIntegrationsProviderPathAndBackwardsCompatiblePaths()
    {
        var options = Options.Create(new OAuthConnectionsOptions
        {
            PublicOrigin = new Uri("https://os.intochat.test"),
        });
        var requests = new OAuthLoginRequests(options, TimeProvider.System);
        var exchange = new OAuthTokenExchange(
            [],
            new EmptyIntegrationResolver(),
            options,
            TimeProvider.System,
            new FakeHttpClientFactory(),
            new ModulePriceListRegistry([]),
            IntoChat.OS.Tests.TestEdge.Authority);
        var flow = new OAuthLoginFlow(requests, exchange, options);

        Assert.Equal("https://os.intochat.test/integrations/github/oauth/callback", flow.CallbackUri("github").AbsoluteUri);

        var unconfiguredOptions = Options.Create(new OAuthConnectionsOptions());
        var fallbackFlow = new OAuthLoginFlow(new OAuthLoginRequests(unconfiguredOptions, TimeProvider.System), exchange, unconfiguredOptions);
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Scheme = "http";
        httpContext.Request.Host = new HostString("localhost", 5080);
        Assert.Equal("http://localhost:5080/integrations/github/oauth/callback", fallbackFlow.CallbackUri("github", httpContext.Request).AbsoluteUri);

        Assert.True(OAuthCallback.TryMatchCallbackPath("/integrations/oauth/callback", out var p0));
        Assert.Equal("", p0);

        Assert.True(OAuthCallback.TryMatchCallbackPath("/integrations/github/oauth/callback", out var p1));
        Assert.Equal("github", p1);

        Assert.True(OAuthCallback.TryMatchCallbackPath("/integrations/google-drive/callback", out var p2));
        Assert.Equal("google-drive", p2);

        Assert.True(OAuthCallback.TryMatchCallbackPath("/connections/oauth/slack/callback", out var p3));
        Assert.Equal("slack", p3);

        Assert.False(OAuthCallback.TryMatchCallbackPath("/integrations/github/registration", out _));
    }

    [Fact]
    public async Task UnsignedIntegrationsWebhookRouteIsNotAcceptedAndReturns404()
    {
        var app = new ApplicationBuilder(new EmptyServiceProvider());
        new OAuthCallback().Map(app);
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();

        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/integrations/other/webhook";
        context.Request.QueryString = new QueryString("?connectionKey=local/connection/other/personal");
        context.Response.Body = new MemoryStream();

        await pipeline(context);

        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task MultiNeuronConnectionsPerBrainAreSupportedAndDisambiguatedByThreePartConnectionKey()
    {
        var tracked = new[]
        {
            ConnectionKeys.For("local", "github", "personal"),
            ConnectionKeys.For("local", "github", "work"),
            ConnectionKeys.For("local", "google-drive", "work"),
        };

        Assert.Equal("neuron://local/connection/github/personal", ConnectionKeys.NeuronUri(tracked[0]));
        Assert.Equal("neuron://local/connection/github/work", ConnectionKeys.NeuronUri(tracked[1]));
        Assert.Equal("neuron://local/connection/google-drive/work", ConnectionKeys.NeuronUri(tracked[2]));

        var personalMatch = ConnectionKeyMatcher.FilterTrackedKeys(tracked, "local", "personal");
        Assert.Single(personalMatch, tracked[0]);

        var disambiguatedByConnector = ConnectionKeyMatcher.FilterTrackedKeys(tracked, "local", "work", connectorId: "github");
        Assert.Single(disambiguatedByConnector, tracked[1]);

        var disambiguatedByFullKey = ConnectionKeyMatcher.FilterTrackedKeys(tracked, "local", "work", connectionKey: "neuron://local/connection/google-drive/work");
        Assert.Single(disambiguatedByFullKey, tracked[2]);
    }

    [Fact]
    public async Task ZeroTokenAuthEnforcementDeniesDirectSecretAccessFromSandboxAndAppPrincipals()
    {
        var appCaller = IntoChat.OS.Tests.TestEdge.Authority.App("local/apps/sandbox", new Actor.Person("ada", "ada"), new BrainId("local"));
        var admission = new GrantAccessAdmissionStage(new AllowAllPolicySource(), new FixedCallerAmbient(appCaller));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            admission.AdmitAsync(
                new NeuronId(new BrainId("system"), "identity.vault", "ada"),
                new AccessCall(typeof(DigitalBrain.Capabilities.Secrets.ISecretVaultPort), "Resolve", OperationAccess.Owner, ReadOnly: false),
                TestContext.Current.CancellationToken).AsTask());

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            admission.AdmitAsync(
                new NeuronId(new BrainId("local"), "connection", "github/personal"),
                new AccessCall(typeof(IConnection), nameof(IConnection.ExportFor), OperationAccess.Internal, ReadOnly: false),
                TestContext.Current.CancellationToken).AsTask());

        using (IntoChat.OS.Tests.TestEdge.Authority.Enter(appCaller))
        {
            var source = new DigitalBrain.Identity.Local.Vault.CachingSecretValueSource(
                (_, _) => ValueTask.FromResult<IReadOnlyList<string>>([]),
                IntoChat.OS.Tests.TestEdge.Callers,
                extraAppCheck: CapabilityGrantPolicy.IsAppCaller);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                async () => await source.CurrentValues(TestContext.Current.CancellationToken));
        }

        var credential = new Credential("gho_secret_access_token_123", "ghr_secret_refresh_token_456");
        Assert.Throws<InvalidOperationException>(ConnectionNeuron<ConnectionState>.AssertZeroTokenReturnType<Credential>);
        Assert.Throws<InvalidOperationException>(ConnectionNeuron<ConnectionState>.AssertZeroTokenReturnType<OAuthGrant>);
        Assert.Throws<InvalidOperationException>(() => ConnectionNeuron<ConnectionState>.AssertZeroTokenReturn("leaked: gho_secret_access_token_123", credential));
        ConnectionNeuron<ConnectionState>.AssertZeroTokenReturn("repo: intochat/os (200 OK)", credential);
    }

    [Fact]
    public void TypedCapabilityPolicyAllowsGrantedAppsAndRejectsUngrantedStrangers()
    {
        var friendApp = "local/apps/creator";
        var strangerApp = "local/apps/stranger";
        var connectionKey = ConnectionKeys.For("local", "github", "personal");
        var creatorGrant = Grant.Tuple("brain:local", $"app:{friendApp}", connectionKey, "repo.contents");

        var friendCaller = IntoChat.OS.Tests.TestEdge.Authority.App(friendApp, new Actor.Person("ada", "ada"), new BrainId("local"));
        var strangerCaller = IntoChat.OS.Tests.TestEdge.Authority.App(strangerApp, new Actor.Person("ada", "ada"), new BrainId("local"));

        var request = new CallRequest
        {
            TargetNeuron = connectionKey,
            Operation = "IGitHub.ReadRepo",
            SemanticTypeIds = ["repo.contents"],
        };
        var friendDecision = CapabilityGrantPolicy.Evaluate(friendCaller, request, null, [creatorGrant]);
        Assert.NotNull(friendDecision);
        Assert.True(friendDecision!.Allowed);

        var strangerDecision = CapabilityGrantPolicy.Evaluate(strangerCaller, request, null, [creatorGrant]);
        Assert.NotNull(strangerDecision);
        Assert.False(strangerDecision!.Allowed);
    }

    [Fact]
    public void CapabilityPolicyFailsClosedOnEmptySemanticTypeIdsAndEnforcesTypedSecretBoundaries()
    {
        var appCaller = IntoChat.OS.Tests.TestEdge.Authority.App("local/apps/calculator", new Actor.Person("ada", "ada"), new BrainId("local"));

        // 1. Foreign target with empty SemanticTypeIds must fail closed (Deny MissingGrant).
        var foreignCall = new CallRequest
        {
            TargetNeuron = "local/connection/postgres/main",
            Operation = "Query",
            SemanticTypeIds = [],
        };
        var foreignDecision = CapabilityGrantPolicy.Evaluate(appCaller, foreignCall, null, []);
        Assert.NotNull(foreignDecision);
        Assert.False(foreignDecision!.Allowed);
        Assert.Equal(CallDenial.MissingGrant, foreignDecision.Denial);

        // 2. Own app target with empty SemanticTypeIds is allowed.
        var ownCall = new CallRequest
        {
            TargetNeuron = "local/apps/calculator",
            Operation = "Compute",
            SemanticTypeIds = [],
        };
        var ownDecision = CapabilityGrantPolicy.Evaluate(appCaller, ownCall, null, []);
        Assert.NotNull(ownDecision);
        Assert.True(ownDecision!.Allowed);

        // 3. Typed secret boundary matches vault neuron and secret namespaces, never benign app names.
        Assert.True(CapabilityGrantPolicy.IsSecretContract(
            new NeuronId(new BrainId("system"), "identity.vault", "ada"),
            new AccessCall(typeof(EmptyIntegrationResolver), "Resolve", OperationAccess.Owner, ReadOnly: false)));
        Assert.False(CapabilityGrantPolicy.IsSecretContract(
            new NeuronId(new BrainId("local"), "apps", "my-vault-helper"),
            new AccessCall(typeof(EmptyIntegrationResolver), "Help", OperationAccess.Owner, ReadOnly: true)));
    }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient { public Caller? Current => current; }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class EmptyIntegrationResolver : IOAuthIntegrationResolver
    {
        public IIntegrationHandle Get(string integrationId) => throw new NotSupportedException();
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class AllowAllPolicySource : IGrantPolicySource
    {
        public ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken)
            => ValueTask.FromResult<CallDecision?>(CallDecision.Allow());
    }
}
