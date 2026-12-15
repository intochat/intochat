using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Identity;
using IntoChat.OS.Authority;
using IntoChat.OS.Kernel.Mcp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Grants;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Grants;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Integration.Security;

public sealed class EdgePresenceSecurityFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SiloAccessCallFilter_RequiresConstructorInjection_HasNoServiceProviderConstructor()
    {
        var ctors = typeof(SiloAccessCallFilter).GetConstructors();
        var ctor = Assert.Single(ctors);
        var paramTypes = ctor.GetParameters().Select(p => p.ParameterType).ToArray();
        // The filter holds no grant stage: grants are admitted only by GrantAccessAdmissionStage inside the AccessGate.
        Assert.Equal([typeof(ICallerAmbient)], paramTypes);
    }

    [Fact]
    public async Task GrantAccessAdmissionStage_FailsClosed_WhenStagesEmptyOrReturnNull()
    {
        var personCaller = IntoChat.OS.Tests.TestEdge.Authority.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(AccountSession.DefaultLogin));
        var ambient = new FixedCallerAmbient(personCaller);
        var target = new NeuronId(new BrainId(AccountSession.DefaultLogin), "app.view", "main");
        var call = new AccessCall(typeof(IProbe), nameof(IProbe.Read), OperationAccess.Owner, ReadOnly: true);

        var undecided = new GrantAccessAdmissionStage(new NullDecisionStage(), ambient);
        var denied = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => undecided.AdmitAsync(target, call, Ct).AsTask());
        Assert.Contains("No authorization stage returned a decision", denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GrainGrantPolicySource_OpenPostureSkip_OnlyAllowsProvenPerson_NeverAppAgentOrScheduler()
    {
        var auth = Options.Create(new AuthOptions { Posture = IdentityPosture.Open });
        var denyingIdentity = new RecordingDenyIdentityClient();
        var mirror = new AuthorityMirror();
        var source = new GrainGrantPolicySource(denyingIdentity, mirror, auth);

        // 1. Proven Owner person skips Open posture grant check and returns explicit Allow (never null).
        var provenPerson = IntoChat.OS.Tests.TestEdge.Authority.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(AccountSession.DefaultLogin));
        var personDecision = await source.AuthorizeAsync(
            provenPerson,
            new CallRequest
            {
                TargetNeuron = "app.view/owner/main",
                Operation = "IView.Read",
                TargetScope = AccountSession.DefaultLogin,
            },
            Ct);
        Assert.NotNull(personDecision);
        Assert.True(personDecision.Allowed);
        Assert.Equal(0, denyingIdentity.AuthorizeCalls);

        // 2. Agent, App, and Scheduler MUST NOT take the Open-posture skip; they evaluate Decide/Identity.
        var agent = IntoChat.OS.Tests.TestEdge.Authority.Agent(new Actor.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin), new BrainId(AccountSession.DefaultLogin));
        var agentDecision = await source.AuthorizeAsync(
            agent,
            new CallRequest
            {
                TargetNeuron = "app.view/owner/main",
                Operation = "IView.Read",
                TargetScope = AccountSession.DefaultLogin,
            },
            Ct);
        Assert.NotNull(agentDecision);
        Assert.False(agentDecision.Allowed);

        var scheduler = IntoChat.OS.Tests.TestEdge.Authority.Scheduler(new BrainId(AccountSession.DefaultLogin));
        var schedulerDecision = await source.AuthorizeAsync(
            scheduler,
            new CallRequest
            {
                TargetNeuron = "app.view/owner/main",
                Operation = "IView.Read",
                TargetScope = AccountSession.DefaultLogin,
            },
            Ct);
        Assert.NotNull(schedulerDecision);
        Assert.False(schedulerDecision.Allowed);

        var arbitraryApp = IntoChat.OS.Tests.TestEdge.Authority.App("untrusted-app", new Actor.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin), new BrainId(AccountSession.DefaultLogin));
        var appDecision = await source.AuthorizeAsync(
            arbitraryApp,
            new CallRequest
            {
                TargetNeuron = "app.view/owner/main",
                Operation = "IView.Read",
                TargetScope = AccountSession.DefaultLogin,
            },
            Ct);
        Assert.NotNull(appDecision);
        Assert.False(appDecision.Allowed);
    }

    [Fact]
    public async Task McpAndOpenRoutes_RequireValidPresenceToken_RejectUnprovedWith401()
    {
        var secret = RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount);
        var token = System.Buffers.Text.Base64Url.EncodeToString(secret);
        var hash = PresenceProof.ComputeTokenHash(secret);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(EdgePresenceSecurityFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AuthKeys.Posture] = nameof(IdentityPosture.Open),
            [PresenceProof.TokenHashConfigurationKey] = hash,
        });
        builder.Services.AddSingleton<IIdentityClient>(new AllowIdentityClient());
        builder.Services.AddIntoChatOSConnections();
        builder.Services.AddIdentity();
        builder.Services.AddIntoChatOSMcp();
        // The host registers the edge authority the session stamps through (a silo host gets it from the runtime).
        builder.Services.AddSingleton(IntoChat.OS.Tests.TestEdge.Authority).AddSingleton(IntoChat.OS.Tests.TestEdge.Callers);

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAccountSession();
        IdentityEndpoints.Map(app);
        app.MapIntoChatOSMcp();
        app.MapGet("/probe/ok", () => Results.Ok(new { ok = true }));

        await app.StartAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

        // Unproved Open loopback calls on both regular routes and /mcp must return 401 Unauthorized (never "local").
        using var unprovedRoute = await client.GetAsync("/probe/ok", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unprovedRoute.StatusCode);

        using var unprovedMcpGet = await client.GetAsync("/mcp", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unprovedMcpGet.StatusCode);

        using var unprovedMcpPost = await client.SendAsync(McpInitializeRequest("/mcp"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unprovedMcpPost.StatusCode);

        using var unprovedBrainMcp = await client.SendAsync(McpInitializeRequest("/brains/owner/mcp"), Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, unprovedBrainMcp.StatusCode);

        // Wrong presence token -> 401
        using var wrongMcp = McpInitializeRequest("/mcp");
        wrongMcp.Headers.Add(PresenceProof.HeaderName, "wrong-token-000000000000000000000000000");
        using var wrongMcpRes = await client.SendAsync(wrongMcp, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongMcpRes.StatusCode);

        // Valid presence token -> 200 OK
        using var validRoute = new HttpRequestMessage(HttpMethod.Get, "/probe/ok");
        validRoute.Headers.Add(PresenceProof.HeaderName, token);
        using var validRouteRes = await client.SendAsync(validRoute, Ct);
        Assert.Equal(HttpStatusCode.OK, validRouteRes.StatusCode);

        using var validMcp = McpInitializeRequest("/mcp");
        validMcp.Headers.Add(PresenceProof.HeaderName, token);
        using var validMcpRes = await client.SendAsync(validMcp, Ct);
        Assert.Equal(HttpStatusCode.OK, validMcpRes.StatusCode);
    }

    // The explicit local-dev opt-in: loopback alone is never enough (the test above proves the default),
    // but an Aspire run mode composes this proof so editors and agents reach /mcp with no token.
    [Theory]
    [InlineData(false, HttpStatusCode.Unauthorized)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task TheLoopbackAgentDoor_TrustsLoopback_OnlyWhenTheDevProfileOptsIn(bool trustLoopback, HttpStatusCode expected)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Production",
            ApplicationName = typeof(EdgePresenceSecurityFacts).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
        });
        builder.WebHost.UseSetting(WebHostDefaults.PreventHostingStartupKey, "true");
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [AuthKeys.Posture] = nameof(IdentityPosture.Open),
            [EdgeOptions.SectionName + ":TrustLoopbackAgents"] = trustLoopback ? "true" : "false",
        });
        builder.Services.AddSingleton<IIdentityClient>(new AllowIdentityClient());
        builder.Services.AddIntoChatOSConnections();
        builder.Services.AddIdentity();
        builder.Services.AddIntoChatOSMcp();
        builder.Services.AddSingleton(IntoChat.OS.Tests.TestEdge.Authority).AddSingleton(IntoChat.OS.Tests.TestEdge.Callers);

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAccountSession();
        app.MapIntoChatOSMcp();
        await app.StartAsync(Ct);

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var mcp = McpInitializeRequest("/mcp");
        using var res = await client.SendAsync(mcp, Ct);
        Assert.Equal(expected, res.StatusCode);

        if (trustLoopback)
        {
            // Local Aspire YARP front forwards from 127.0.0.1 / Docker host-bridge with localhost X-Forwarded-Host: admitted.
            using var localYarp = McpInitializeRequest("/mcp");
            localYarp.Headers.TryAddWithoutValidation("X-Forwarded-For", "172.18.0.1");
            localYarp.Headers.TryAddWithoutValidation("X-Forwarded-Host", "localhost:5080");
            using var localYarpRes = await client.SendAsync(localYarp, Ct);
            Assert.Equal(HttpStatusCode.OK, localYarpRes.StatusCode);

            // Public tunnel / external reverse proxy forwarding an external IP or host: strictly refused!
            using var publicTunnel = McpInitializeRequest("/mcp");
            publicTunnel.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.42");
            publicTunnel.Headers.TryAddWithoutValidation("X-Forwarded-Host", "my-brain.trycloudflare.com");
            using var publicTunnelRes = await client.SendAsync(publicTunnel, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, publicTunnelRes.StatusCode);
        }
    }

    private static HttpRequestMessage McpInitializeRequest(string path)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                Encoding.UTF8,
                "application/json"),
        };
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        return req;
    }

    private sealed class FixedCallerAmbient(Caller? current) : ICallerAmbient
    {
        public Caller? Current => current;
        public IDisposable Enter(Caller caller) => throw new NotSupportedException();
    }

    public interface IProbe
    {
        Task Read();
    }

    private sealed class NullDecisionStage : IGrantPolicySource
    {
        public ValueTask<CallDecision?> AuthorizeAsync(Caller? caller, CallRequest request, CancellationToken cancellationToken = default)
            => ValueTask.FromResult<CallDecision?>(null);
    }

    private sealed class RecordingDenyIdentityClient : IIdentityClient
    {
        public int AuthorizeCalls { get; private set; }
        public Task<Account?> ReadAccount(string accountId) => Task.FromResult<Account?>(null);
        public Task<Account?> OwnerOfBrain(string brainId) => Task.FromResult<Account?>(null);
        public Task EnsureAccount(Account account) => Task.CompletedTask;
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw new NotSupportedException();
        public Task<BrainProvision> EnsureBrain(Member owner) => throw new NotSupportedException();
        public Task<BrainProvision> ProvisionOwner(Member owner) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string principalId) => Task.FromResult(true);
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw new NotSupportedException();
        public Task<BrainProvision?> CompleteRegistration(string principalId) => Task.FromResult<BrainProvision?>(null);
        public Task<BrainEntry[]> BrainsOf(string principalId) => Task.FromResult<BrainEntry[]>([]);
        public Task<BrainKind> KindOf(string brainScopeId) => Task.FromResult(BrainKind.Personal);
        public Task<bool> BrainExists(string brainScopeId) => Task.FromResult(true);
        public Task<Member?> Membership(string brainScopeId, string principalId) => Task.FromResult<Member?>(null);
        public Task<Member?> EnsureMember(Member member) => Task.FromResult<Member?>(member);
        public Task RemoveMember(string brainScopeId, string accountId) => Task.CompletedTask;
        public Task RemovePrincipalMember(string brainScopeId, string principalId) => Task.CompletedTask;
        public Task<CallDecision?> Authorize(Caller? caller, CallRequest request)
        {
            AuthorizeCalls++;
            return Task.FromResult<CallDecision?>(CallDecision.Deny(CallDenial.MissingGrant, "Denied by test identity client."));
        }
        public Task<Grant[]> ListGrants(string brainScopeId) => Task.FromResult<Grant[]>([]);
        public Task<Grant> GrantAsOwner(string brainId, Grant grant) => Task.FromResult(grant);
        public Task RevokeAsOwner(string brainId, string grantId) => Task.CompletedTask;
        public Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null) => throw new NotSupportedException();
    }

    private sealed class AllowIdentityClient : IIdentityClient
    {
        public Task<Account?> ReadAccount(string accountId) => Task.FromResult<Account?>(null);
        public Task<Account?> OwnerOfBrain(string brainId) => Task.FromResult<Account?>(null);
        public Task EnsureAccount(Account account) => Task.CompletedTask;
        public Task<BrainProvision> CreateBrain(string accountId, string principalId, string operationId, string displayName, BrainKind kind) => throw new NotSupportedException();
        public Task<BrainProvision> EnsureBrain(Member owner) => throw new NotSupportedException();
        public Task<BrainProvision> ProvisionOwner(Member owner) => throw new NotSupportedException();
        public Task<bool> IsRegistered(string principalId) => Task.FromResult(true);
        public Task<BrainProvision> RegisterPrincipal(string principalId, string displayName) => throw new NotSupportedException();
        public Task<BrainProvision?> CompleteRegistration(string principalId) => Task.FromResult<BrainProvision?>(null);
        public Task<BrainEntry[]> BrainsOf(string principalId) => Task.FromResult<BrainEntry[]>([]);
        public Task<BrainKind> KindOf(string brainScopeId) => Task.FromResult(BrainKind.Personal);
        public Task<bool> BrainExists(string brainScopeId) => Task.FromResult(true);
        public Task<Member?> Membership(string brainScopeId, string principalId) => Task.FromResult<Member?>(new Member
        {
            PrincipalId = principalId,
            AccountId = AccountSession.DefaultLogin,
            BrainId = brainScopeId,
            Role = MemberRole.Owner,
            DisplayName = principalId,
            JoinedAt = DateTimeOffset.UtcNow,
        });
        public Task<Member?> EnsureMember(Member member) => Task.FromResult<Member?>(member);
        public Task RemoveMember(string brainScopeId, string accountId) => Task.CompletedTask;
        public Task RemovePrincipalMember(string brainScopeId, string principalId) => Task.CompletedTask;
        public Task<CallDecision?> Authorize(Caller? caller, CallRequest request) => Task.FromResult<CallDecision?>(CallDecision.Allow());
        public Task<Grant[]> ListGrants(string brainScopeId) => Task.FromResult<Grant[]>([]);
        public Task<Grant> GrantAsOwner(string brainId, Grant grant) => Task.FromResult(grant);
        public Task RevokeAsOwner(string brainId, string grantId) => Task.CompletedTask;
        public Task<BrainProvision> RedeemExternalTicket(string issuer, string email, string? displayName = null) => throw new NotSupportedException();
    }
}
