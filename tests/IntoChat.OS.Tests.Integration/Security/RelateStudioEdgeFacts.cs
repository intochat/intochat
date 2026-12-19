using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Testing;
using IntoChat.OS.Kernel.AspireServer;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.DependencyInjection;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Tests.Integration.Security;

// The RelateDB studio through the real identity edge: a whole local OS host with the dashboard on, real sessions and presence
// proof, and nothing stamped by the fact. Only the kernel owner, in person, opens it.
public sealed class RelateStudioEdgeFacts(RelateStudioEdgeFacts.StudioKernelFixture fixture)
    : IClassFixture<RelateStudioEdgeFacts.StudioKernelFixture>
{
    private const string Password = "correct-horse-battery-staple";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Gate20EdgeApprovalWallFacts.EdgeKernelHarness Host => fixture.Host;

    [Fact]
    public async Task The_kernel_owner_proved_present_opens_the_studio_and_runs_a_read()
    {
        using var page = new HttpRequestMessage(HttpMethod.Get, RelateDashboard.TrailingPath);
        page.Headers.Add(PresenceProof.HeaderName, Host.PresenceToken);
        using var pageRes = await Host.Client.SendAsync(page, Ct);
        Assert.Equal(HttpStatusCode.OK, pageRes.StatusCode);
        Assert.Contains("RelateDB Studio", await pageRes.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        using var query = new HttpRequestMessage(HttpMethod.Post, RelateDashboard.QueryApiPath) { Content = JsonContent.Create(new { cypher = "RETURN 42 AS answer" }) };
        query.Headers.Add(PresenceProof.HeaderName, Host.PresenceToken);
        query.Headers.Add("Origin", Host.BaseAddress.GetLeftPart(UriPartial.Authority));
        using var queryRes = await Host.Client.SendAsync(query, Ct);
        Assert.Equal(HttpStatusCode.OK, queryRes.StatusCode);

        using var write = new HttpRequestMessage(HttpMethod.Post, RelateDashboard.QueryApiPath) { Content = JsonContent.Create(new { cypher = "CREATE (:Probe)" }) };
        write.Headers.Add(PresenceProof.HeaderName, Host.PresenceToken);
        write.Headers.Add("Origin", Host.BaseAddress.GetLeftPart(UriPartial.Authority));
        using var writeRes = await Host.Client.SendAsync(write, Ct);
        var payload = await writeRes.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.False(payload.GetProperty("succeeded").GetBoolean());
    }

    [Fact]
    public async Task No_session_and_no_presence_proof_gets_401()
    {
        using var res = await Host.Client.GetAsync(RelateDashboard.TrailingPath, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public async Task A_wrong_presence_proof_gets_401()
    {
        using var page = new HttpRequestMessage(HttpMethod.Get, RelateDashboard.TrailingPath);
        page.Headers.Add(PresenceProof.HeaderName, "not-the-token");
        using var res = await Host.Client.SendAsync(page, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    // A person who registered on this kernel owns a brain of their own, which is not the kernel owner's: the studio is the kernel owner's tool.
    [Fact]
    public async Task A_signed_in_owner_of_another_brain_is_refused()
    {
        using var alice = await SignedInAsync("alice-relate");
        await AssertRefusedAsync(alice);
    }

    [Fact]
    public async Task A_member_of_the_kernel_owners_brain_is_refused()
    {
        using var bob = await SignedInAsync("bob-relate");
        var identity = Host.Services.GetRequiredService<IIdentityClient>();
        var edge = Host.Services.GetRequiredService<EdgeAuthority>();
        using (edge.Enter(TestCallers.Stand(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, new BrainId(Host.Scope)), Standing.Owner)))
        {
            Assert.NotNull(await identity.EnsureMember(new Member
            {
                PrincipalId = "bob-relate",
                AccountId = "bob-relate",
                BrainId = Host.Scope,
                Role = MemberRole.Member,
                DisplayName = "Bob",
                JoinedAt = DateTimeOffset.UtcNow,
            }));
        }

        // Bob switches his session into the kernel owner's brain, as a member.
        using var select = await bob.PostAsJsonAsync("/identity/session/brain", new { accountId = AccountSession.DefaultLogin, brainId = AccountSession.DefaultLogin }, Ct);
        Assert.Equal(HttpStatusCode.OK, select.StatusCode);
        await AssertRefusedAsync(bob);
    }

    [Fact]
    public async Task A_day0_ephemeral_visitor_is_refused()
    {
        using var handler = new HttpClientHandler { CookieContainer = new CookieContainer() };
        using var visitor = new HttpClient(handler) { BaseAddress = Host.BaseAddress };
        using var session = await visitor.GetAsync("/identity/session", Ct);
        Assert.True(session.IsSuccessStatusCode, $"Day0 session: {(int)session.StatusCode}");
        Assert.NotEmpty(handler.CookieContainer.GetCookies(Host.BaseAddress));
        // The guest door refuses a try session on every route that is not a guest door, before the studio's own gate.
        await AssertRefusedAsync(visitor, studioRefuses: false);
    }

    private async Task<HttpClient> SignedInAsync(string principal)
    {
        var handler = new HttpClientHandler { CookieContainer = new CookieContainer() };
        var client = new HttpClient(handler, disposeHandler: true) { BaseAddress = Host.BaseAddress };
        using var register = await client.PostAsJsonAsync("/identity/register", new { principalId = principal, password = Password, displayName = principal }, Ct);
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        using var login = await client.PostAsJsonAsync("/identity/login", new { principalId = principal, password = Password }, Ct);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    // studioRefuses: the studio's own gate answers (its body); otherwise an earlier edge gate refuses before the studio runs.
    private async Task AssertRefusedAsync(HttpClient client, bool studioRefuses = true)
    {
        using var page = await client.GetAsync(RelateDashboard.TrailingPath, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, page.StatusCode);
        if (studioRefuses)
        {
            Assert.Contains("owner presence required", await page.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        using var graph = await client.GetAsync(RelateDashboard.GraphApiPath, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, graph.StatusCode);

        using var query = new HttpRequestMessage(HttpMethod.Post, RelateDashboard.QueryApiPath) { Content = JsonContent.Create(new { cypher = "RETURN 1 AS x" }) };
        query.Headers.Add("Origin", Host.BaseAddress.GetLeftPart(UriPartial.Authority));
        using var queryRes = await client.SendAsync(query, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, queryRes.StatusCode);
    }

    public sealed class StudioKernelFixture : IAsyncLifetime
    {
        internal Gate20EdgeApprovalWallFacts.EdgeKernelHarness Host { get; private set; } = null!;

        public async ValueTask InitializeAsync()
            => Host = await Gate20EdgeApprovalWallFacts.EdgeKernelHarness.StartAsync(
                CancellationToken.None,
                configure: static builder => builder.Configuration[AuthKeys.Day0EphemeralTry] = "true",
                dashboard: true);

        public async ValueTask DisposeAsync()
        {
            if (Host is not null) { await Host.DisposeAsync(); }
        }
    }
}
