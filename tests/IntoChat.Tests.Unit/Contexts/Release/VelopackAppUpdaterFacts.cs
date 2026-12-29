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
}
