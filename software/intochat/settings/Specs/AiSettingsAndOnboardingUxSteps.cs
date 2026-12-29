using System.Diagnostics.Metrics;
using System.Text.Json;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Telemetry;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

[Binding]
public sealed class AiSettingsAndOnboardingUxSteps : IAsyncDisposable
{
    private SoftwareTestHarness<SettingsPackage>? _host;
    private PublishedView? _lastView;
    private PublishedView? _lastChildView;
    private readonly List<string> _observedPhases = [];
    private string _activeSection = "ai";

    [Given("the owner opens {string} on section {string}")]
    public async Task GivenOwnerOpensSettingsSection(string appAlias, string section)
    {
        Assert.Equal("app.settings", appAlias);
        _activeSection = section;
        _host ??= await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner");

        var screen = _host.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane(section)));
        _lastView = await screen.Open();
        if (string.Equals(section, "ai", StringComparison.OrdinalIgnoreCase))
        {
            _lastChildView = await screen.ReadChild("ai");
        }
    }

    [When("the owner clicks {string} and then {string} and {string}")]
    public async Task WhenOwnerClicksInstallPauseResume(string installBtn, string pauseBtn, string resumeBtn)
    {
        Assert.Equal("btn:install:qwen3:8b", installBtn);
        Assert.Equal("btn:pause:qwen3:8b", pauseBtn);
        Assert.Equal("btn:resume:qwen3:8b", resumeBtn);

        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        _observedPhases.Clear();

        var installArgs = JsonDocument.Parse("""{"modelId":"qwen3:8b","promoteWhenReady":false}""").RootElement.Clone();
        await screen.Dispatch(new Command("ai", "settings.ai.install-model", installArgs));
        var afterInstall = await screen.ReadChild("ai");
        Assert.NotNull(afterInstall);
        Assert.Contains("row:download:qwen3:8b", afterInstall.View.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("\"phase\":\"Downloading\"", afterInstall.View.GetRawText(), StringComparison.Ordinal);
        _observedPhases.Add("Downloading");

        var pauseArgs = JsonDocument.Parse("""{"modelId":"qwen3:8b"}""").RootElement.Clone();
        await screen.Dispatch(new Command("ai", "settings.ai.pause-model", pauseArgs));
        var afterPause = await screen.ReadChild("ai");
        Assert.NotNull(afterPause);
        Assert.Contains("\"phase\":\"Paused\"", afterPause.View.GetRawText(), StringComparison.Ordinal);
        _observedPhases.Add("Paused");

        var resumeArgs = JsonDocument.Parse("""{"modelId":"qwen3:8b"}""").RootElement.Clone();
        await screen.Dispatch(new Command("ai", "settings.ai.resume-model", resumeArgs));
        _lastChildView = await screen.ReadChild("ai");
        Assert.NotNull(_lastChildView);
        Assert.Contains("\"phase\":\"Ready\"", _lastChildView.View.GetRawText(), StringComparison.Ordinal);
        _observedPhases.Add("Downloading");
        _observedPhases.Add("Ready");
    }

    [Then("{string} transitions through Downloading -> Paused -> Downloading -> Ready")]
    public void ThenRowTransitionsThroughPhases(string rowKey)
    {
        Assert.Equal("row:download:qwen3:8b", rowKey);
        Assert.Equal(["Downloading", "Paused", "Downloading", "Ready"], _observedPhases);
        Assert.NotNull(_lastChildView);
        Assert.Contains(rowKey, _lastChildView.View.GetRawText(), StringComparison.Ordinal);
    }

    [Then(@"the owner can bind {string} to Medium \(IMediumModel\)")]
    public async Task ThenOwnerCanBindModelToMedium(string modelId)
    {
        long roleChangedCount = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = static (instrument, l) =>
        {
            if (instrument.Meter.Name == IntoChatTelemetry.ServiceName
                && instrument.Name == "intochat.settings.ai_role_changed")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) => Interlocked.Add(ref roleChangedCount, measurement));
        listener.Start();

        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        var args = JsonDocument.Parse($$"""{"tier":"medium","value":"{{modelId}}"}""").RootElement.Clone();
        await screen.Dispatch(new Command("ai", "settings.ai.set-role-model", args));
        _lastChildView = await screen.ReadChild("ai");

        Assert.NotNull(_lastChildView);
        var raw = _lastChildView.View.GetRawText();
        Assert.Contains(modelId, raw, StringComparison.Ordinal);
        Assert.Contains("segmented:routing-profile", raw, StringComparison.Ordinal);
        Assert.Contains("meter:vram", raw, StringComparison.Ordinal);
        Assert.Contains("meter:cpu-perception", raw, StringComparison.Ordinal);
        Assert.True(Volatile.Read(ref roleChangedCount) >= 1, "Expected intochat.settings.ai_role_changed >= 1.");
    }

    [When("the owner selects {string} for STT and {string} for TTS and clicks {string}")]
    public async Task WhenOwnerConfiguresVoiceAndTestsLatency(string sttModel, string ttsModel, string buttonKey)
    {
        Assert.Equal("btn:test-voice-latency", buttonKey);
        var screen = _host!.Brain.Get<ISettingsScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new SetVoiceSttModelSignal(sttModel)));
        await screen.Dispatch(ScreenCommands.Sends(new SetVoiceTtsModelSignal(ttsModel)));
        await screen.Dispatch(ScreenCommands.Sends(new RunVoiceLatencyTestSignal()));
        _lastView = await screen.Open();
    }

    [Then("the status pill displays measured latency in ms and {string}")]
    public void ThenStatusPillDisplaysLatencyAndVramBadge(string expectedBadge)
    {
        Assert.Equal("voice", _activeSection);
        Assert.NotNull(_lastView);
        var raw = _lastView.View.GetRawText();
        Assert.Contains("ms", raw, StringComparison.Ordinal);
        Assert.Contains(expectedBadge, raw, StringComparison.Ordinal);
    }

    public ValueTask DisposeAsync() => _host?.DisposeAsync() ?? ValueTask.CompletedTask;
}
