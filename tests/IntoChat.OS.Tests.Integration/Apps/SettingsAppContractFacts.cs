using DigitalBrain;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using Xunit;

namespace IntoChat.OS.Tests.Integration.Apps;

public sealed class SettingsAppContractFacts : AppConcurrencyAndIsolationContract<SettingsApp, FlagshipAppsRuntimeFixture>
{
    private readonly FlagshipAppsRuntimeFixture _fixture;

    public SettingsAppContractFacts(FlagshipAppsRuntimeFixture fixture) : base(fixture) => _fixture = fixture;

    protected override string? ConcurrentCommandKey => "nav-desktop";

    [Theory, MemberData(nameof(NeuronRuntimeKinds.Both), MemberType = typeof(NeuronRuntimeKinds))]
    public async Task Navigation_SwitchesToDesktopSection_ViaAppSession(NeuronRuntimeKind kind)
    {
        var ct = TestContext.Current.CancellationToken;
        var key = $"desktop-{Guid.NewGuid():N}";
        await using var app = await Open(kind, key, ct);

        app.ShouldDisplayText("Settings").ShouldDisplayText("General");

        await app.Click("nav-desktop", ct);
        app.ShouldDisplayText("Desktop & Dock");

        // The section body is drawn by the General sub-screen, a child of the session's screen: read it through the parent.
        var runtime = await _fixture.Runtime(kind);
        await runtime.Idle();
        using (runtime.Edge.Enter(runtime.Edge.Person("app-session", "app-session-account", runtime.Brain)))
        {
            var general = await runtime.Get<IScreen>(new NeuronId(runtime.Brain, "app.settings", key)).ReadChild("general");
            Assert.NotNull(general);
            var text = general!.View.GetRawText();
            Assert.Contains("OS bar indicators", text, StringComparison.Ordinal);
        }
    }
}
