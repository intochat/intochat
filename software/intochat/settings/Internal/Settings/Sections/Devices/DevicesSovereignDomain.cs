using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Rules;
using IntoChat.Sdk.Sandbox.Rules;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Software.Settings.Internal.Settings.Fields;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Identity.Devices;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Devices;

internal sealed partial class DevicesSettingsDomain
{
    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetDeviceConsentAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetDeviceConsent request)
    {
        var inModels = SettingsCommandRouter.SubScreenOf(state.Section, state.SubPage) == "models";
        var current = state.Devices.GetConsent(request.Key, inModels, state.Models);
        var vars = state.Devices.Variables ?? state.Models.Variables ?? (await turn.TryReadUserSettingsAsync())?.Variables;
        var statusLabel = inModels ? "Settings · models" : "Devices";
        if (current is null || current == request.IsOn || SettingsRules.IsManaged(vars, request.Key))
        {
            return (state, new SettingsActionResult(statusLabel));
        }

        var on = request.IsOn;
        if (request.Key != SettingsControls.AllowLanMobile && await TryUpdateLinkConsentAsync(turn, request.Key, on) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused));
        }

        if (await TryPersistAuthorityConsentAsync(turn, request.Key, on) is { } authRefusal)
        {
            return (state, SettingsActionResult.Refused(authRefusal));
        }

        ApplyLocalHostConsentEffects(turn, request.Key, on);
        var nextDevices = state.Devices.WithConsent(request.Key, on);
        var nextModels = request.Key == SettingsControls.AllowClientCodeSandbox ? state.Models with { AllowClientCodeSandbox = on } : state.Models;
        return (state with { Devices = nextDevices, Models = nextModels }, new SettingsActionResult(statusLabel));
    }

    private static Task<Rejected?> TryUpdateLinkConsentAsync(SettingsTurn turn, string key, bool on)
        => TryCallDeviceLinkAsync(turn, key switch
        {
            SettingsControls.AllowClientCodeSandbox => link => link.SetAllowClientCodeSandbox(on),
            SettingsControls.AllowWindowsFolderGateway => link => link.SetAllowWindowsFolderGateway(on),
            SettingsControls.AllowConsole => link => link.SetAllowConsole(on),
            _ => link => link.SetAllowConnectedEngineering(on),
        });

    private static async Task<Rejected?> TryPersistAuthorityConsentAsync(SettingsTurn turn, string key, bool on)
    {
        if (turn.OptionalNeuron<IDeviceAuthority>(IDeviceAuthority.DefaultKey) is not { } authority)
        {
            return null;
        }

        try { await authority.SetConsent(key, on); return null; }
        catch (UnauthorizedAccessException refused)
        {
            turn.Log.LogWarning(refused, "The device consent authority refused a change from Settings.");
            return ConsentRefusal;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Could not persist device consent {Key} in IDeviceAuthority.", key);
            return new Rejected("settings.set-device-consent", ["persistence-failed"], ["Not saved: your device consent could not be written to this brain."]);
        }
    }

    private void ApplyLocalHostConsentEffects(SettingsTurn turn, string key, bool on)
    {
        switch (key)
        {
            case SettingsControls.AllowClientCodeSandbox: codeSandboxConsent?.Set(on); break;
            case SettingsControls.AllowWindowsFolderGateway: resourceConsent?.SetAllowWindowsFolderGateway(on); break;
            case SettingsControls.AllowConsole: resourceConsent?.SetAllowConsole(on); break;
            case SettingsControls.AllowLanMobile: PersistLanMobileSetting(turn, on); break;
            default: engineeringConsent?.SetAllowConnectedEngineering(on); break;
        }
    }

    private void PersistLanMobileSetting(SettingsTurn turn, bool on)
    {
        try
        {
            var home = configuration?[IntoChatOSNames.HomeKey]
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
            DesktopNetworkSettings.Write(Path.Combine(home, "run"), new DesktopNetworkSettings(AllowLanMobile: on));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping desktop network settings persistence."); }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RevokeMeshPeerAsync(SettingsTurn turn, SettingsAppState state, SettingsRevokeMeshPeer request)
    {
        if (turn.OptionalNeuron<IMesh>(IMesh.DefaultKey) is not { } mesh) { return FailPairing(state, "Sovereign Mesh neuron is unavailable in this host."); }
        try
        {
            var snap = await mesh.RevokePeer(request.PeerId);
            return (state with { Devices = state.Devices with { MeshStatus = snap } }, new SettingsActionResult($"Revoked Mesh peer '{request.PeerId}' (epoch {snap.RevocationEpoch})."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException) { return FailPairing(state, ex.Message); }
    }

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> CheckSystemUpdateAsync(SettingsAppState state)
        => RunSystemUpdateActionAsync(state, async port =>
        {
            var snap = await port.CheckForSystemUpdateAsync();
            var msg = snap.AvailableRelease is { } rel ? $"Found verified Sovereign OS update v{rel.Version}." : $"Sovereign OS v{snap.CurrentVersion} is up to date.";
            return (state with { Devices = state.Devices with { SystemUpdate = snap } }, new SettingsActionResult(msg));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> StageSystemUpdateAsync(SettingsAppState state)
        => RunSystemUpdateActionAsync(state, async port =>
        {
            var snap = await port.StageSystemUpdateAsync();
            return (state with { Devices = state.Devices with { SystemUpdate = snap } }, new SettingsActionResult($"Staged Sovereign OS v{snap.StagedSlotVersion} with verified dm-verity root."));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> RebootIntoUpdateAsync(SettingsAppState state)
        => RunSystemUpdateActionAsync(state, async port =>
        {
            await port.RebootIntoStagedUpdateAsync();
            return (state, new SettingsActionResult("Rebooting into verified Sovereign OS update in 3s…"));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> RunSiliconSelfTestAsync(SettingsAppState state)
        => RunSystemUpdateActionAsync(state, async port =>
        {
            var report = await port.RunSiliconSelfTestAsync();
            return (state with { Devices = state.Devices with { SiliconSelfTest = report } },
                new SettingsActionResult($"Silicon self-test passed ({report.OpenWanTcpPortsCount} open WAN TCP ports, {report.PanelRefreshRateHz}Hz)."));
        });

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RunSystemUpdateActionAsync(
        SettingsAppState state, Func<IHostHardwareStatusPort, Task<(SettingsAppState, SettingsActionResult)>> action)
    {
        if (hostPort is not { IsSystemUpdateAvailable: true }) { return FailPairing(state, "SystemLifecycle update neuron is unavailable in this host."); }
        try { return await action(hostPort); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException or IOException) { return FailPairing(state, ex.Message); }
    }
}