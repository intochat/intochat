using Xunit;
using System.Reflection;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Testing;
using Orleans;

namespace IntoChat.Software.Settings.Specs;

public sealed class SettingsPackageFacts
{
    [Fact]
    public void PackageAssemblyAndContractsHostAreValid()
    {
        var asm = typeof(SettingsPackage).Assembly;
        var metadata = asm.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(static m => m.Key == "IntoChat.ContractsHost");
        Assert.Equal("true", metadata?.Value);
    }

    [Fact]
    public async Task VoiceSettings_renders_hardware_pickers_live_mic_meter_and_speaker_test_without_model_registry()
    {
        await using var harness = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);
        var screen = harness.Get<ISettingsScreen>("default");

        await screen.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("voice")));
        await screen.Dispatch(ScreenCommands.Sends(new SyncVoiceAudioDevicesSignal("""{"mics":["USB Studio Mic"],"speakers":["Studio Monitors"]}""")));
        await screen.Dispatch(ScreenCommands.Sends(new SetVoiceDefaultMicSignal("USB Studio Mic")));
        await screen.Dispatch(ScreenCommands.Sends(new SetVoiceDefaultSpeakerSignal("Studio Monitors")));
        await screen.Dispatch(ScreenCommands.Sends(new SyncVoiceMicLevelSignal("""{"active":true,"level":0.64,"status":"Input detected on USB Studio Mic"}""")));
        await screen.Dispatch(ScreenCommands.Sends(new SyncVoiceSpeakerTestSignal("Played test tone on Studio Monitors.")));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();
        Assert.Contains("\"key\":\"panel:voice-hardware\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"select:voice-mic\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"select:voice-speaker\"", json, StringComparison.Ordinal);
        Assert.Contains("System Default", json, StringComparison.Ordinal);
        Assert.Contains("USB Studio Mic", json, StringComparison.Ordinal);
        Assert.Contains("Studio Monitors", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:test-mic-input\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"meter:voice-mic-level\"", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:test-speaker-tone\"", json, StringComparison.Ordinal);
        Assert.Contains("Played test tone on Studio Monitors.", json, StringComparison.Ordinal);
        Assert.Contains("\"key\":\"btn:test-voice-latency\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsShellState_appends_voice_device_field_ids_without_reordering_existing_ids()
    {
        var micId = typeof(SettingsShellState).GetProperty(nameof(SettingsShellState.SelectedMic))?.GetCustomAttribute<IdAttribute>();
        var speakerId = typeof(SettingsShellState).GetProperty(nameof(SettingsShellState.SelectedSpeaker))?.GetCustomAttribute<IdAttribute>();
        Assert.Equal(46u, micId?.Id);
        Assert.Equal(47u, speakerId?.Id);
    }
}
