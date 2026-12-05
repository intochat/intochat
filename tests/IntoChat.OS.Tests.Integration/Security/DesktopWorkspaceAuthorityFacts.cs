using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter;
using IntoChat.OS.Modules.Flutter.Viewport;
using IntoChat.OS.Modules.Flutter.Workspace;
using Microsoft.Extensions.DependencyInjection;
using EdgeKernelHarness = IntoChat.OS.Tests.Integration.Security.Gate20EdgeApprovalWallFacts.EdgeKernelHarness;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Tests.Integration.Security;

public sealed class DesktopWorkspaceAuthorityFacts(Gate20EdgeApprovalWallFacts.EdgeKernelFixture fixture)
    : IClassFixture<Gate20EdgeApprovalWallFacts.EdgeKernelFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task DirectAndForeignAppWorkspaceApplyCalls_AreStillRefusedByRealWorkspaceNeuron()
    {
        var harness = fixture.Host;

        await EventuallyAsync(
            () => SendAsync(harness, HttpMethod.Get, "/apps/ino"),
            r => r.Status == HttpStatusCode.OK,
            "Ino app was never installed.");

        var brainId = new BrainId(harness.Scope);
        var edge = harness.Services.GetRequiredService<EdgeAuthority>();
        var workspace = SiloNeurons.Get<IWorkspace>(harness.Services, IWorkspace.Key(harness.Scope));
        WorkspaceState current;
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainId)))
        {
            current = await workspace.Read();
        }

        var update = new WorkspaceUpdate(
            [new WorkspaceViewRef("files", IntoChat.OS.Host.Primitives.AppRef.Of(brainId, "files").Key, "full", "")],
            "files",
            []);

        // 1. Direct human person caller cannot call IWorkspace.Apply directly.
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainId)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                workspace.Apply(update, "direct-person-op", current.Revision));
        }

        // 2. Non-shell app caller cannot call IWorkspace.Apply or mutate a shell viewport.
        var foreignAppKey = IntoChat.OS.Host.Primitives.AppRef.Of(brainId, "calculator").Key;
        var shellViewport = SiloNeurons.Get<IViewport>(
            harness.Services,
            IntoChat.OS.Host.Primitives.AppRef.Of(brainId, "ino").ChildNeuron(UIVocabulary.ViewportType, "window/w-1"));
        ViewportState currentVp;
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, brainId)))
        {
            currentVp = await shellViewport.Read();
        }
        using (edge.Enter(edge.App(foreignAppKey, new Actor.Person(AppPrincipal.Id(foreignAppKey), AccountSession.DefaultLogin), brainId)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                workspace.Apply(update, "foreign-app-op", current.Revision));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                shellViewport.Set(new WorkspaceViewRef("hijack", foreignAppKey, "full", ""), currentVp.Revision));
        }

        // 3. Cross-brain caller cannot mutate another brain's shell viewport.
        var foreignBrain = new BrainId("other-brain");
        using (edge.Enter(edge.Person(AccountSession.DefaultLogin, AccountSession.DefaultLogin, foreignBrain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
                shellViewport.Set(new WorkspaceViewRef("hijack", foreignAppKey, "full", ""), currentVp.Revision));
        }
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(
        EdgeKernelHarness harness,
        HttpMethod method,
        string relativeBrainRoute,
        object? body = null)
    {
        var path = $"/brains/{harness.Scope}{relativeBrainRoute}";
        using var request = new HttpRequestMessage(method, path);
        request.Headers.Add(PresenceProof.HeaderName, harness.PresenceToken);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        using var response = await harness.Client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(HttpStatusCode Status, string Body)> EventuallyAsync(
        Func<Task<(HttpStatusCode Status, string Body)>> probe,
        Func<(HttpStatusCode Status, string Body), bool> done,
        string failureMessage)
    {
        var latest = await probe();
        for (var i = 0; i < 400 && !done(latest); i++)
        {
            await Task.Delay(50, Ct);
            latest = await probe();
        }

        Assert.True(done(latest), $"{failureMessage} Last: {latest.Status} {latest.Body}");
        return latest;
    }
}
