using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Testing;
using IntoChat.Sdk.UI.Host.Protocol.Viewport;
using IntoChat.Sdk.UI.Host.Protocol.Workspace;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.UI.Specs;

[Binding]
public sealed class UiHostSteps : IAsyncDisposable
{
    private SoftwareTestHarness<UiHostPackage>? _host;
    private InvalidOperationException? _lastError;

    [Given("the UI host runtime is running")]
    public async Task GivenUiHostIsRunning()
    {
        _host ??= await SoftwareTestHarness<UiHostPackage>.StartAsync(
            mode: SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner");
    }

    [When("I set viewport {string} to app {string} at revision {long}")]
    public async Task WhenSetViewport(string name, string appId, long expectedRevision)
    {
        using var _ = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("owner"), "owner"));
        var viewport = _host!.Brain.Get<IViewport>(name);
        await viewport.Set(new WorkspaceViewRef("v1", appId, "default", "main"), expectedRevision);
    }

    [Then("viewport {string} has revision {long} and targets app {string}")]
    public async Task ThenViewportHasRevision(string name, long revision, string appId)
    {
        using var _ = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("owner"), "owner"));
        var state = await _host!.Brain.Get<IViewport>(name).Read();
        Assert.Equal(revision, state.Revision);
        Assert.NotNull(state.Target);
        Assert.Equal(appId, state.Target.App);
    }

    [When("I try to set viewport {string} to app {string} at stale revision {long}")]
    public async Task WhenTryStaleSet(string name, string appId, long staleRevision)
    {
        try
        {
            using var _ = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId("owner"), "owner"));
            var viewport = _host!.Brain.Get<IViewport>(name);
            await viewport.Set(new WorkspaceViewRef("v2", appId, "default", "main"), staleRevision);
        }
        catch (InvalidOperationException ex)
        {
            _lastError = ex;
        }
    }

    [Then("the viewport update fails with a revision conflict")]
    public void ThenFailsWithRevisionConflict()
    {
        Assert.NotNull(_lastError);
        Assert.Contains("revision mismatch", _lastError.Message, StringComparison.OrdinalIgnoreCase);
    }

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
