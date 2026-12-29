using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http.OAuth;
using IntoChat.Identity.Authority;
using IntoChat.Identity.Connections;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Orleans;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace IntoChat.Authority;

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
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            options,
            TimeProvider.System,
            new FakeHttpClientFactory(),
            IntoChat.Tests.TestEdge.Authority);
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
        var appCaller = IntoChat.Tests.TestEdge.Authority.App("local/apps/sandbox", new Actor.Person("ada", "ada"), new BrainId("local"));
        var gate = new AccessGate(new FixedCallerAmbient(appCaller));

        var vaultMethod = typeof(IntoChat.Sdk.Secrets.ISecretVaultPort).GetMethods()[0];
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            gate.Admit(
                new NeuronId(new BrainId("system"), "identity.vault", "ada"),
                new IntoChat.Kernel.CallDescriptor(vaultMethod.Name, vaultMethod.GetParameters().Length, vaultMethod.ReturnType, (_, _) => Task.FromResult<object?>(null))
                {
                    Contract = typeof(IntoChat.Sdk.Secrets.ISecretVaultPort),
                    Method = vaultMethod,
                    Access = OperationAccess.Owner,
                },
                TestContext.Current.CancellationToken).AsTask());

        var exportMethod = typeof(IConnection).GetMethod(nameof(IConnection.ExportFor))!;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            gate.Admit(
                new NeuronId(new BrainId("local"), "connection", "github/personal"),
                new IntoChat.Kernel.CallDescriptor(exportMethod.Name, exportMethod.GetParameters().Length, exportMethod.ReturnType, (_, _) => Task.FromResult<object?>(null))
                {
                    Contract = typeof(IConnection),
                    Method = exportMethod,
                    Access = OperationAccess.Internal,
                },
                TestContext.Current.CancellationToken).AsTask());

        using (IntoChat.Tests.TestEdge.Authority.Enter(appCaller))
        {
            var source = new IntoChat.Host.Vault.CachingSecretValueSource(
                (_, _) => ValueTask.FromResult<IReadOnlyList<string>>([]),
                IntoChat.Tests.TestEdge.Callers);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(
                async () => await source.CurrentValues(TestContext.Current.CancellationToken));
        }

        var credential = new Credential("gho_secret_access_token_123", "ghr_secret_refresh_token_456");
        Assert.Throws<InvalidOperationException>(ConnectionCredentialGuard.AssertZeroTokenReturnType<Credential>);
        Assert.Throws<InvalidOperationException>(ConnectionCredentialGuard.AssertZeroTokenReturnType<OAuthGrant>);
        Assert.Throws<InvalidOperationException>(() => ConnectionCredentialGuard.AssertZeroTokenReturn("leaked: gho_secret_access_token_123", credential));
        ConnectionCredentialGuard.AssertZeroTokenReturn("repo: intochat/os (200 OK)", credential);
    }

    [Fact]
    public void TypedCapabilityPolicyAllowsGrantedAppsAndRejectsUngrantedStrangers()
    {
        var friendApp = "local/apps/creator";
        var strangerApp = "local/apps/stranger";
        var connectionKey = ConnectionKeys.For("local", "github", "personal");
        var creatorGrant = Grant.Tuple("brain:local", $"app:{friendApp}", connectionKey, GrantRelations.Run);

        var friendCaller = IntoChat.Tests.TestEdge.Authority.App(friendApp, new Actor.Person("ada", "ada"), new BrainId("local"));
        var strangerCaller = IntoChat.Tests.TestEdge.Authority.App(strangerApp, new Actor.Person("ada", "ada"), new BrainId("local"));

        var request = new CallRequest
        {
            TargetNeuron = connectionKey,
            Operation = "IGitHub.ReadRepo",
        };
        var friendDecision = BrainAuthorityDecisions.EvaluateGrants(friendCaller, request, null, [creatorGrant]);
        Assert.True(friendDecision.Allowed);

        var strangerDecision = BrainAuthorityDecisions.EvaluateGrants(strangerCaller, request, null, [creatorGrant]);
        Assert.False(strangerDecision.Allowed);
    }

    [Fact]
    public void CapabilityPolicyFailsClosedOnForeignTargetsAndEnforcesTypedSecretBoundaries()
    {
        var appCaller = IntoChat.Tests.TestEdge.Authority.App("local/apps/calculator", new Actor.Person("ada", "ada"), new BrainId("local"));

        var foreignCall = new CallRequest
        {
            TargetNeuron = "local/connection/postgres/main",
            Operation = "Query",
        };
        var foreignDecision = BrainAuthorityDecisions.EvaluateGrants(appCaller, foreignCall, null, []);
        Assert.False(foreignDecision.Allowed);
        Assert.Equal(CallDenial.MissingGrant, foreignDecision.Denial);

        var ownCall = new CallRequest
        {
            TargetNeuron = "local/apps/calculator",
            Operation = "Compute",
        };
        var ownDecision = BrainAuthorityDecisions.EvaluateGrants(appCaller, ownCall, null, []);
        Assert.True(ownDecision.Allowed);

        Assert.True(AccessGate.IsSecretContract(
            new NeuronId(new BrainId("system"), "identity.vault", "ada"),
            typeof(EmptyIntegrationResolver)));
        Assert.False(AccessGate.IsSecretContract(
            new NeuronId(new BrainId("local"), "apps", "my-vault-helper"),
            typeof(EmptyIntegrationResolver)));
    }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient { public Caller? Current => current; }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class EmptyIntegrationResolver
    {
    }

    private sealed class FakeHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }
}
