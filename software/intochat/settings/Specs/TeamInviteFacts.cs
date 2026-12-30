using System.Net;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Sdk.Cloud.Organisations;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class TeamInviteFacts
{
    [Fact]
    public async Task InviteModalSendsCloudInviteRendersPendingListAndRevokes()
    {
        var ct = TestContext.Current.CancellationToken;
        var fakeCloud = new FakeCloudInvitePort();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ICloudInvitePort>(fakeCloud),
            ct: ct);

        var screen = host.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("people")));
        await screen.Dispatch(ScreenCommands.Sends(new OpenTeamInviteModalSignal()));

        var modalView = await screen.Open();
        Assert.NotNull(modalView);
        var modalJson = modalView.View.GetRawText();
        Assert.Contains("modal:team-invite", modalJson, StringComparison.Ordinal);
        Assert.Contains("Invite a teammate", modalJson, StringComparison.Ordinal);
        Assert.Contains("Send invite", modalJson, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new SetTeamInviteEmailSignal("bob@example.com")));
        await screen.Dispatch(ScreenCommands.Sends(new SetTeamInviteRoleSignal("Admin")));
        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal()));

        Assert.Single(fakeCloud.Sent);
        Assert.Equal("bob@example.com", fakeCloud.Sent[0].Email);
        Assert.Equal("Admin", fakeCloud.Sent[0].Role);

        var afterSend = await screen.Open();
        Assert.NotNull(afterSend);
        var afterSendJson = afterSend.View.GetRawText();
        Assert.DoesNotContain("modal:team-invite", afterSendJson, StringComparison.Ordinal);
        Assert.Contains("b***@example.com", afterSendJson, StringComparison.Ordinal);
        Assert.Contains("Admin", afterSendJson, StringComparison.Ordinal);
        Assert.Contains("Revoke", afterSendJson, StringComparison.Ordinal);

        var inviteId = fakeCloud.Pending[0].InviteId;
        await screen.Dispatch(ScreenCommands.Sends(new RevokeTeamInviteSignal(inviteId.ToString("D"))));
        Assert.Contains(inviteId, fakeCloud.Revoked);

        var afterRevoke = await screen.Open();
        Assert.NotNull(afterRevoke);
        var afterRevokeJson = afterRevoke.View.GetRawText();
        Assert.DoesNotContain("b***@example.com", afterRevokeJson, StringComparison.Ordinal);
        Assert.Contains("Revoked pending invitation.", afterRevokeJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InviteSurfacesAlreadyMemberRateLimitedSendFailedAndForbiddenCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        var retryAt = new DateTimeOffset(2026, 12, 29, 12, 30, 0, TimeSpan.Zero);
        var fakeCloud = new FakeCloudInvitePort
        {
            NextOutcome = "INVITE_ALREADY_MEMBER",
        };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ICloudInvitePort>(fakeCloud),
            ct: ct);

        var screen = host.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("team")));

        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal("ada@example.com", "Member")));
        var alreadyView = await ReadRawViewAsync(screen);
        Assert.Contains("already a member", alreadyView, StringComparison.OrdinalIgnoreCase);

        fakeCloud.NextOutcome = "INVITE_RATE_LIMITED";
        fakeCloud.NextRetryAt = retryAt;
        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal("bob@example.com", "Member")));
        var rateLimitedView = await ReadRawViewAsync(screen);
        Assert.Contains("INVITE_RATE_LIMITED", rateLimitedView, StringComparison.Ordinal);
        Assert.Contains("2026-12-29 12:30 UTC", rateLimitedView, StringComparison.Ordinal);

        fakeCloud.NextOutcome = "INVITED";
        fakeCloud.NextRetryAt = null;
        fakeCloud.NextSendFailed = true;
        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal("carol@example.com", "Member")));
        var sendFailedView = await ReadRawViewAsync(screen);
        Assert.Contains("Send failed", sendFailedView, StringComparison.Ordinal);
        Assert.Contains("delivery failed", sendFailedView, StringComparison.OrdinalIgnoreCase);

        await screen.Dispatch(ScreenCommands.Sends(new RevokeTeamInviteSignal("not-a-guid")));
        var badIdView = await ReadRawViewAsync(screen);
        Assert.Contains("invalid invite ID", badIdView, StringComparison.OrdinalIgnoreCase);

        fakeCloud.ThrowOnNext = new CloudInviteException("FORBIDDEN", 403);
        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal("dave@example.com", "Admin")));
        var forbiddenView = await ReadRawViewAsync(screen);
        Assert.Contains("Only organisation administrators", forbiddenView, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LocalOnlyBrainFallsBackTo24hFriendCodeViaMeshPort()
    {
        var ct = TestContext.Current.CancellationToken;
        var fakeMesh = new FakeMeshSettingsPort();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "local-owner",
            configureFakes: services => services.AddSingleton<IMeshSettingsPort>(fakeMesh),
            ct: ct);

        var screen = host.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("people")));
        await screen.Dispatch(ScreenCommands.Sends(new OpenTeamInviteModalSignal()));
        await screen.Dispatch(ScreenCommands.Sends(new SubmitTeamInviteSignal("friend@example.com", "Member")));

        Assert.Equal(1, fakeMesh.GenerateCalls);
        var view = await ReadRawViewAsync(screen);
        Assert.Contains("intochat://peer/v1?stub-24h-code", view, StringComparison.Ordinal);
        Assert.Contains("24h friend invite code", view, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Open Mesh Devices", view, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CloudInviteHttpClientSpeaksAdminInviteWireContract()
    {
        var ct = TestContext.Current.CancellationToken;
        var inviteId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var createdAt = new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
        var requests = new List<(HttpMethod Method, string Path, string? Body)>();

        using var handler = new StubHttpMessageHandler(async (req, token) =>
        {
            var body = req.Content is null ? null : await req.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            requests.Add((req.Method, req.RequestUri!.AbsolutePath, body));

            if (req.Method == HttpMethod.Post && req.RequestUri.AbsolutePath == CloudInviteRoutes.InvitesPath)
            {
                var json = JsonSerializer.Serialize(
                    [new CloudInviteResult("b***@example.com", inviteId, "INVITED", null)],
                    CloudInviteJsonContext.Default.CloudInviteResultArray);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }

            if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath == CloudInviteRoutes.InvitesPath)
            {
                var json = JsonSerializer.Serialize(
                    [new CloudPendingInvite(inviteId, "b***@example.com", "Admin", createdAt, createdAt.AddDays(7), createdAt, true)],
                    CloudInviteJsonContext.Default.CloudPendingInviteArray);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }

            if (req.Method == HttpMethod.Delete && req.RequestUri.AbsolutePath == CloudInviteRoutes.RevokePath(inviteId))
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.Forbidden)
            {
                Content = new StringContent("{\"code\":\"FORBIDDEN\"}", Encoding.UTF8, "application/json"),
            };
        });

        using var http = new StubHttpClient(handler) { BaseAddress = new Uri("https://cloud.intochat.test") };
        var client = new CloudInviteHttpClient(http);

        var sent = await client.SendInvitesAsync(["bob@example.com"], "Admin", ct);
        Assert.Single(sent);
        Assert.Equal("INVITED", sent[0].Outcome);
        Assert.Equal(inviteId, sent[0].InviteId);
        Assert.Contains("\"role\":\"Admin\"", requests[0].Body!, StringComparison.Ordinal);

        var pending = await client.ListPendingInvitesAsync(ct);
        Assert.Single(pending);
        Assert.True(pending[0].LastSendFailed);
        Assert.Equal("Admin", pending[0].Role);

        await client.RevokeInviteAsync(inviteId, ct);
        Assert.Equal(HttpMethod.Delete, requests[2].Method);
        Assert.Equal($"/organisation/invites/{inviteId:D}", requests[2].Path);

        var error = await Assert.ThrowsAsync<CloudInviteException>(() => client.RevokeInviteAsync(Guid.NewGuid(), ct));
        Assert.Equal("FORBIDDEN", error.Code);
        Assert.Equal(403, error.StatusCode);
    }

    private static async Task<string> ReadRawViewAsync(ISettingsScreen screen)
    {
        var published = await screen.Open();
        Assert.NotNull(published);
        return published.View.GetRawText();
    }

    private sealed class StubHttpClient(HttpMessageHandler handler) : HttpClient(handler);

    private sealed class FakeCloudInvitePort : ICloudInvitePort
    {
        public List<(string Email, string Role)> Sent { get; } = [];
        public List<CloudPendingInvite> Pending { get; } = [];
        public List<Guid> Revoked { get; } = [];
        public string NextOutcome { get; set; } = "INVITED";
        public DateTimeOffset? NextRetryAt { get; set; }
        public bool NextSendFailed { get; set; }
        public Exception? ThrowOnNext { get; set; }

        public Task<CloudInviteResult[]> SendInvitesAsync(string[] emails, string role, CancellationToken ct = default)
        {
            if (ThrowOnNext is { } ex)
            {
                ThrowOnNext = null;
                throw ex;
            }

            var results = new List<CloudInviteResult>();
            foreach (var email in emails)
            {
                Sent.Add((email, role));
                var masked = Mask(email);
                if (NextOutcome is "INVITED" or "RESENT")
                {
                    var id = Guid.NewGuid();
                    var now = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);
                    Pending.Add(new CloudPendingInvite(id, masked, role, now, now.AddDays(7), now, NextSendFailed));
                    results.Add(new CloudInviteResult(masked, id, NextOutcome, null));
                }
                else
                {
                    results.Add(new CloudInviteResult(masked, null, NextOutcome, NextRetryAt));
                }
            }

            return Task.FromResult(results.ToArray());
        }

        public Task<CloudPendingInvite[]> ListPendingInvitesAsync(CancellationToken ct = default)
            => Task.FromResult(Pending.ToArray());

        public Task RevokeInviteAsync(Guid inviteId, CancellationToken ct = default)
        {
            Revoked.Add(inviteId);
            Pending.RemoveAll(item => item.InviteId == inviteId);
            return Task.CompletedTask;
        }

        private static string Mask(string email)
        {
            var at = email.IndexOf('@', StringComparison.Ordinal);
            return at > 0 ? $"{email[0]}***{email[at..]}" : email;
        }
    }

    private sealed class FakeMeshSettingsPort : IMeshSettingsPort
    {
        public int GenerateCalls { get; private set; }
        public string? LocalWireGuardPublicKeyBase64 => null;

        public HostMeshTunnelStatus GetTunnelStatus()
            => new(HostMeshTunnelMode.IdleZeroWanPorts, 0, 0, string.Empty, null, null, []);

        public Task<HostMeshTunnelStatus> ReconcilePeersAsync(IReadOnlyList<MeshPeerTarget> peers, bool probeStun, CancellationToken ct = default)
            => Task.FromResult(GetTunnelStatus());

        public Task<HostGeneratedMeshInvite> GenerateInviteAsync(string brainId, string displayName, DateTimeOffset issuedAtUtc, CancellationToken ct = default)
        {
            GenerateCalls++;
            return Task.FromResult(new HostGeneratedMeshInvite("intochat://peer/v1?stub-24h-code", "<svg/>"));
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }
}
