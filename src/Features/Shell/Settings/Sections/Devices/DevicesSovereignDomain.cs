using DigitalBrain.Rules;
using IntoChat.ComputeFabric;
using IntoChat.Mesh;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity.Contracts.Devices;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed partial class DevicesSettingsDomain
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

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> UpdateGpuSharePolicyAsync(SettingsTurn turn, SettingsAppState state, SettingsUpdateGpuSharePolicy request)
        => RunComputeActionAsync(state, turn, async computeNode =>
        {
            var basePolicy = state.Devices.ComputeFabric?.SharePolicy ?? new GpuSharePolicy(true, false);
            var updated = basePolicy with
            {
                AllowPersonalPairCluster = request.AllowPair,
                AllowMeshFriendLending = request.AllowMeshFriends,
                MinBatteryPercentOnUnplugged = request.MinBatteryPercent,
                MaxGpuTemperatureCelsius = request.MaxTempC,
                PauseDuringOwnerVoiceCall = request.PauseDuringVoiceCall,
            };
            var snapshot = await computeNode.UpdateSharePolicy(updated);
            return (state with { Devices = state.Devices with { ComputeFabric = snapshot } }, new SettingsActionResult("Updated Sovereign GPU sharing policy."));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> StartNvidiaPairPinAsync(SettingsTurn turn, SettingsAppState state, SettingsStartNvidiaPairPin request)
        => RunComputeActionAsync(state, turn, async computeNode =>
        {
            var label = string.IsNullOrWhiteSpace(request.ClusterLabel) ? "Personal RTX Cluster" : request.ClusterLabel.Trim();
            var ticket = await computeNode.StartNvidiaPairPinPairing(label);
            var next = state.Devices with { ActivePairPinTicket = ticket, DevicePairingFeedback = $"Generated NVIDIA PAIR 6-digit PIN ({ticket.SixDigitPin}) valid for 5 minutes on wg-personal0.", DevicePairingFeedbackIsError = false };
            return (state with { Devices = next }, new SettingsActionResult("Started NVIDIA PAIR 6-digit PIN pairing."));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> CompleteNvidiaPairPinAsync(SettingsTurn turn, SettingsAppState state, SettingsCompleteNvidiaPairPin request)
        => RunComputeActionAsync(state, turn, async computeNode =>
        {
            var snapshot = await computeNode.CompleteNvidiaPairPinPairing(request.PeerEndpoint, request.SixDigitPin);
            var next = state.Devices with { ComputeFabric = snapshot, ActivePairPinTicket = null, DevicePairingFeedback = $"Paired personal GPU node at {request.PeerEndpoint}.", DevicePairingFeedbackIsError = false };
            return (state with { Devices = next }, new SettingsActionResult("Completed NVIDIA PAIR cluster pairing."));
        });

    public Task<(SettingsAppState Next, SettingsActionResult Outcome)> RemoveNvidiaPairNodeAsync(SettingsTurn turn, SettingsAppState state, SettingsRemoveNvidiaPairNode request)
        => RunComputeActionAsync(state, turn, async computeNode =>
        {
            var snapshot = await computeNode.RemovePairedNode(request.NodeId);
            return (state with { Devices = state.Devices with { ComputeFabric = snapshot } }, new SettingsActionResult($"Removed paired GPU node '{request.NodeId}'."));
        });

    private static async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RunComputeActionAsync(
        SettingsAppState state, SettingsTurn turn, Func<IComputeNode, Task<(SettingsAppState, SettingsActionResult)>> action)
    {
        if (turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is not { } computeNode) { return FailPairing(state, "ComputeFabric neuron is unavailable in this host."); }
        try { return await action(computeNode); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Security.Cryptography.CryptographicException)
        {
            return FailPairing(state, ex.Message);
        }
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
