using IntoChat.OS.Supervisor.Updates;
using IntoChat.Updates;
using Velopack.Sources;

namespace IntoChat.Tests.Unit.Contexts.Release;

public sealed class VelopackAppUpdaterFacts
{
    [Fact]
    public void ResolveUpdateSource_UsesSimpleWebSourceWhenOverrideUrlProvided()
    {
        var source = VelopackAppUpdater.ResolveUpdateSource("http://127.0.0.1:18991/", "stable");
        Assert.IsType<SimpleWebSource>(source);
    }

    [Fact]
    public void ResolveUpdateSource_DefaultsToGithubSource()
    {
        var source = VelopackAppUpdater.ResolveUpdateSource(null, "stable");
        Assert.IsType<GithubSource>(source);
    }

    [Fact]
    public void ResolveRidChannel_ReturnsNonEmptyRidToken()
    {
        var channel = VelopackAppUpdater.ResolveRidChannel();
        Assert.Contains("-", channel, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Updater_UninstalledMode_ReportsNotInstalledAndTogglesAutoUpdates()
    {
        await using var updater = new VelopackAppUpdater(createManager: false);
        Assert.Equal(AppUpdatePhase.NotInstalled, updater.CurrentStatus.Phase);
        Assert.True(updater.CurrentStatus.AutoUpdatesEnabled);

        var paused = updater.SetAutoUpdates(false);
        Assert.False(paused.AutoUpdatesEnabled);

        var checkedStatus = await updater.CheckForUpdatesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(AppUpdatePhase.NotInstalled, checkedStatus.Phase);
    }

    [Fact]
    public async Task LoopbackIpcServer_EnforcesConstantTimeTokenAuth()
    {
        await using var updater = new VelopackAppUpdater(createManager: false);
        var (url, token) = updater.StartLoopbackIpcServer("secret-updater-token-123");

        using var http = new HttpClient();
        using var unauthResp = await http.GetAsync($"{url}/status", TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, unauthResp.StatusCode);

        using var wrongReq = new HttpRequestMessage(HttpMethod.Get, $"{url}/status");
        wrongReq.Headers.Add(VelopackAppUpdater.UpdaterTokenHeaderName, "wrong-token");
        using var wrongResp = await http.SendAsync(wrongReq, TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        using var validReq = new HttpRequestMessage(HttpMethod.Get, $"{url}/status");
        validReq.Headers.Add(VelopackAppUpdater.UpdaterTokenHeaderName, token);
        using var validResp = await http.SendAsync(validReq, TestContext.Current.CancellationToken);
        Assert.Equal(System.Net.HttpStatusCode.OK, validResp.StatusCode);
    }
}
