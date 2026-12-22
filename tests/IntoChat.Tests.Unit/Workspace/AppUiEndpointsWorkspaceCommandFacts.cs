using DigitalBrain;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Modules.Flutter;
using IntoChat.Modules.Flutter.Workspace;
using Microsoft.AspNetCore.Http;

namespace IntoChat.Tests.Unit.Workspace;

public sealed class AppUiEndpointsWorkspaceCommandFacts
{
    private const string Scope = "owner";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class TestOSProxies(TestHost os) : INeuronProxies
    {
        public T Get<T>(NeuronId target) where T : class => os.Get<T>(target);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_open_and_close_app_is_idempotent_on_real_WorkspaceNeuron()
    {
        await using var os = TestHost.Local().Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);

        var proxies = new TestOSProxies(os);
        var ws = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));

        var openResult = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.open", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(openResult).StatusCode);

        var opened = await ws.Read();
        var staleRevision = opened.Revision;
        Assert.Contains($"{Scope}/apps/calculator", opened.Open);

        var firstClose = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(firstClose).StatusCode);

        var afterFirstClose = await ws.Read();
        Assert.DoesNotContain($"{Scope}/apps/calculator", afterFirstClose.Open);
        Assert.DoesNotContain(afterFirstClose.OpenViews ?? [], v => v.App == $"{Scope}/apps/calculator");

        var secondClose = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "calculator"),
            proxies,
            Scope,
            Ct,
            caller);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(secondClose).StatusCode);

        var staleRetryState = await ws.Close($"{Scope}/apps/calculator", "stale-close-retry", staleRevision);
        Assert.Equal(afterFirstClose.Revision, staleRetryState.Revision);
        Assert.DoesNotContain($"{Scope}/apps/calculator", staleRetryState.Open);
    }

    [Fact]
    public async Task ExecuteWorkspaceCommand_close_app_unknown_app_returns_200_without_bumping_revision()
    {
        await using var os = TestHost.Local().Register(typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly);
        var brainId = new BrainId(Scope);
        var caller = os.Edge.Person(Scope, Scope, brainId);
        using var _ = os.Edge.Enter(caller);

        var proxies = new TestOSProxies(os);
        var ws = os.Get<IWorkspace>(new NeuronId(brainId, IWorkspace.Type, IWorkspace.DefaultKey));
        var before = await ws.Read();

        var result = await AppUiEndpoints.ExecuteWorkspaceCommand(
            new WorkspaceCommandRequest("desktop.close-app", AppId: "nonexistent-unknown-app"),
            proxies,
            Scope,
            Ct,
            caller);

        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var after = await ws.Read();
        Assert.Equal(before.Revision, after.Revision);
    }
}
