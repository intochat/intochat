using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.ComputeFabric;
using IntoChat.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.SystemLifecycle;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity.Contracts.Devices;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Apps.Settings.Sections;


public sealed class DevicesSettingsDomain(
    IConfiguration? configuration = null,
    IPendingDeviceEnrollmentStore? pendingStore = null,
    IConnectedComputeRouter? computeRouter = null,
    IClientCodeSandboxConsent? codeSandboxConsent = null,
    IClientResourceConsent? resourceConsent = null,
    IClientEngineeringConsent? engineeringConsent = null,
    Action<Uri>? openBrowser = null,
    DynamicMeshTrustStore? meshTrustStore = null,
    UserspaceWireGuardTunnelSupervisor? tunnelSupervisor = null,
    StunHolePuncher? stunPuncher = null)
{
    internal const string ConsentRefused = "Only the brain's owner, signed in on this PC, can change what this PC lends the brain.";
    internal static Rejected ConsentRefusal => new("settings.set-device-consent", ["device-link.owner-only"], [ConsentRefused]);

    public async Task<DevicesSettingsState> HydrateAsync(SettingsTurn turn, DevicesSettingsState current, UserSettingsState? user)
    {
        var isCloud = ResolveIsCloudTopology(current);
        var pending = !isCloud ? pendingStore?.Current : null;
        var vars = user?.Variables ?? current.Variables ?? [];

        var next = current with
        {
            IsCloudTopology = isCloud,
            CloudLinkUrl = ResolveCloudLinkUrl(current),
            Variables = vars,
            AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, current.AllowClientCodeSandbox),
            AllowWindowsFolderGateway = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowWindowsFolderGatewayVariableKey, current.AllowWindowsFolderGateway),
            AllowConsole = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowConsoleVariableKey, current.AllowConsole),
            AllowConnectedEngineering = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowConnectedEngineeringVariableKey, current.AllowConnectedEngineering),
            AllowLanMobile = SettingsRules.ResolveStoredBool(vars, SettingsControls.AllowLanMobileVariableKey, current.AllowLanMobile),
            PendingEnrollmentServerOrigin = pending?.ServerOrigin.GetLeftPart(UriPartial.Authority),
            PendingEnrollmentExpiresAt = pending?.ExpiresAt,
        };

        if (turn.OptionalNeuron<IDeviceAuthority>(IDeviceAuthority.DefaultKey) is { } authority)
        {
            try
            {
                var authorityState = await authority.Read();
                if (!authorityState.MigratedFromLegacy)
                {
                    var legacySnapshot = new DeviceConsentState(
                        AllowClientCodeSandbox: next.AllowClientCodeSandbox,
                        AllowWindowsFolderGateway: next.AllowWindowsFolderGateway,
                        AllowConsole: next.AllowConsole,
                        AllowConnectedEngineering: next.AllowConnectedEngineering,
                        AllowLanMobile: next.AllowLanMobile,
                        MigratedFromLegacy: true);
                    authorityState = await authority.MigrateFromLegacy(legacySnapshot);
                }

                next = next with
                {
                    AllowClientCodeSandbox = authorityState.AllowClientCodeSandbox,
                    AllowWindowsFolderGateway = authorityState.AllowWindowsFolderGateway,
                    AllowConsole = authorityState.AllowConsole,
                    AllowConnectedEngineering = authorityState.AllowConnectedEngineering,
                    AllowLanMobile = authorityState.AllowLanMobile,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogDebug(ex, "Skipping IDeviceAuthority.Read.");
            }
        }

        if (!isCloud && turn.OptionalNeuron<IDeviceLink>("device-link") is { } link)
        {
            try { next = next.ApplyLinkStatus(await link.Status(), preserveStoredToggles: true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IDeviceLink.Status."); }
        }

        if (!isCloud && turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is { } computeNode)
        {
            try { next = next with { ComputeFabric = await computeNode.Read() }; }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IComputeNode.Read."); }
        }

        if (!isCloud && turn.OptionalNeuron<IMesh>(IMesh.DefaultKey) is { } mesh)
        {
            try
            {
                var meshSnap = await mesh.Status();
                next = next with
                {
                    MeshStatus = meshSnap,
                    MeshTunnelStatus = tunnelSupervisor is not null
                        ? await tunnelSupervisor.ReconcilePeersAsync(meshSnap.Peers, probeStun: false)
                        : next.MeshTunnelStatus,
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IMesh.Status."); }
        }
        else if (tunnelSupervisor is not null)
        {
            next = next with { MeshTunnelStatus = tunnelSupervisor.GetStatus() };
        }

        if (turn.OptionalNeuron<IIntoChatCloud>(IIntoChatCloud.DefaultKey) is { } cloudVfs)
        {
            try { next = next with { IntoChatCloud = await cloudVfs.Status() }; }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IIntoChatCloud.Status."); }
        }

        if (!isCloud && turn.OptionalNeuron<ISystemUpdate>(ISystemUpdate.DefaultKey) is { } sysUpdate)
        {
            try { next = next with { SystemUpdate = await sysUpdate.Status() }; }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping ISystemUpdate.Status."); }
        }

        if (isCloud && turn.OptionalNeuron<IDeviceEnrollment>("device-enrollment") is { } enrollment)
        {
            try
            {
                var enrolled = await enrollment.List();
                var liveNodes = computeRouter is not null && turn.BrainId is { Value.Length: > 0 } brain
                    ? await computeRouter.ListNodesAsync(brain)
                    : [];
                var byMachine = liveNodes.ToDictionary(static n => n.MachineId, StringComparer.Ordinal);
                next = next with
                {
                    EnrolledDevices = enrolled.Select(d =>
                    {
                        byMachine.TryGetValue(d.MachineId, out var live);
                        return new SettingsEnrolledDeviceRow(
                            d.MachineId, string.IsNullOrWhiteSpace(d.Name) ? d.MachineId : d.Name,
                            !d.Revoked && live is { Status: ComputeNodeStatus.Online }, d.Revoked, d.EnrolledAt,
                            live?.LastHeartbeatAt, live?.AdvertisedCapabilities ?? [], live?.ConsentedFolderLabels ?? []);
                    }).ToArray(),
                };
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IDeviceEnrollment.List."); }
        }

        return next;
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RefreshAsync(SettingsTurn turn, SettingsAppState state)
        => (state with { Devices = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync()) }, new SettingsActionResult("Devices"));

    public (SettingsAppState Next, SettingsActionResult Outcome) LaunchBrowserPairing(
        SettingsTurn turn, SettingsAppState state, SettingsLaunchBrowserPairing request)
    {
        var cloudBase = ResolveCloudLinkUrl(state.Devices, request.CloudUrl);
        if (!DeviceEnrollUri.TryParseServer(cloudBase, out var serverUri, out var error))
        {
            return FailPairing(state, error ?? "Cloud URL is invalid.");
        }

        var target = DeviceEnrollUri.BuildBrowserLinkUrl(serverUri);
        if (openBrowser is not null)
        {
            try
            {
                openBrowser(target);
                return (
                    state with
                    {
                        Devices = state.Devices with
                        {
                            CloudLinkUrl = cloudBase,
                            DevicePairingFeedback = $"Opened {target.AbsoluteUri} in your browser. Complete sign-in to pair this PC.",
                            DevicePairingFeedbackIsError = false,
                        },
                    },
                    new SettingsActionResult("Opened browser pairing flow."));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogWarning(ex, "Could not launch browser for cloud pairing at {Url}.", target.AbsoluteUri);
            }
        }

        var copyable = $"Open {target.AbsoluteUri} in your browser to sign in and pair this PC.";
        return (
            state with { Devices = state.Devices with { CloudLinkUrl = cloudBase, DevicePairingFeedback = copyable, DevicePairingFeedbackIsError = false } },
            new SettingsActionResult("Ready to pair in browser."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> PairDeviceAsync(
        SettingsTurn turn, SettingsAppState state, SettingsPairDevice request)
    {
        var rawServer = string.IsNullOrWhiteSpace(request.Server) ? ResolveCloudLinkUrl(state.Devices) : request.Server;
        if (!DeviceEnrollUri.TryParseServer(rawServer, out var serverUri, out var serverError)) { return FailPairing(state, serverError ?? "Invalid server URL."); }
        if (!DeviceEnrollUri.ValidateCode(request.Code, out var parsedCode, out var codeError)) { return FailPairing(state, codeError ?? "Invalid pairing code."); }
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable."); }

        try
        {
            var status = await link.Join(serverUri!, parsedCode);
            var nextDevices = state.Devices.ApplyLinkStatus(status) with
            {
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri!.Host}.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult($"Connected this PC to {serverUri.Host}."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            turn.Log.LogWarning(ex, "Device pairing failed in Settings.");
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConfirmPendingEnrollmentAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (pendingStore is null || !pendingStore.TryConsume(out var serverUri, out var parsedCode) || serverUri is null)
        {
            return FailPairing(state, "No pending link request to confirm.", clearPending: true);
        }
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link)
        {
            return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable.", clearPending: true);
        }

        try
        {
            var status = await link.Join(serverUri, parsedCode);
            var nextDevices = state.Devices.ApplyLinkStatus(status) with
            {
                PendingEnrollmentServerOrigin = null,
                PendingEnrollmentExpiresAt = null,
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri.GetLeftPart(UriPartial.Authority)}.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult($"Connected this PC to {serverUri.Host}."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            turn.Log.LogWarning(ex, "Confirming pending device enrollment failed in Settings.");
            return FailPairing(state, ex.Message, clearPending: true);
        }
    }

    public (SettingsAppState Next, SettingsActionResult Outcome) CancelPendingEnrollment(SettingsAppState state)
    {
        pendingStore?.Clear();
        const string msg = "Cancelled pending link request.";
        return (state with { Devices = state.Devices.WithFeedback(msg, isError: false, clearPending: true) }, new SettingsActionResult(msg));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> DisconnectDeviceAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link)
        {
            return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable.");
        }
        try
        {
            await link.Leave();
            var status = await link.Status();
            var nextDevices = state.Devices.ApplyLinkStatus(status).WithFeedback("Disconnected this PC from IntoChat Cloud.");
            return (state with { Devices = nextDevices }, new SettingsActionResult("Disconnected this PC."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            turn.Log.LogWarning(ex, "Disconnecting device link failed in Settings.");
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MintEnrollmentCodeAsync(
        SettingsTurn turn, SettingsAppState state, SettingsMintEnrollmentCode request)
    {
        if (turn.OptionalNeuron<IDeviceEnrollment>("device-enrollment") is not { } enrollment)
        {
            return FailPairing(state, "Device enrollment is unavailable in this host.", "Device enrollment is unavailable.");
        }

        try
        {
            var code = await enrollment.Mint();
            var expiresAt = turn.Time.GetUtcNow() + Code.Validity;
            var handoffUri = DeviceEnrollUri.Build(new Uri(ResolveCloudLinkUrl(state.Devices, request.ServerUrl), UriKind.Absolute), code).OriginalString;
            var refreshed = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync());
            var nextDevices = refreshed with
            {
                MintedEnrollmentCode = code.Value,
                MintedEnrollmentExpiresAt = expiresAt,
                MintedEnrollmentHandoffUri = handoffUri,
                DevicePairingFeedback = "Generated a single-use pairing code.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult("Generated device pairing code."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RevokeEnrolledDeviceAsync(
        SettingsTurn turn, SettingsAppState state, SettingsRevokeEnrolledDevice request)
    {
        if (string.IsNullOrWhiteSpace(request.MachineId)) { return (state, new SettingsActionResult("No machine id specified.")); }
        if (turn.OptionalNeuron<IDeviceEnrollment>("device-enrollment") is not { } enrollment)
        {
            return FailPairing(state, "Device enrollment is unavailable in this host.", "Device enrollment is unavailable.");
        }

        try
        {
            var machineId = request.MachineId.Trim();
            await enrollment.Revoke(machineId);
            if (computeRouter is not null && turn.BrainId is { Value.Length: > 0 } brain) { await computeRouter.MarkOfflineAsync(brain, machineId); }
            var refreshed = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync());
            var msg = $"Revoked device '{machineId}'.";
            return (state with { Devices = refreshed.WithFeedback(msg) }, new SettingsActionResult(msg));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetDeviceConsentAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetDeviceConsent request)
    {
        var inModels = SettingsApp.SubScreenOf(state.Section, state.SubPage) == "models";
        var current = state.Devices.GetConsent(request.Key, inModels, state.Models);
        var vars = state.Devices.Variables ?? state.Models.Variables ?? (await turn.TryReadUserSettingsAsync())?.Variables;
        var statusLabel = inModels ? "Settings · models" : "Devices";
        if (current is null || current == request.IsOn || SettingsRules.IsManaged(vars, request.Key))
        {
            return (state, new SettingsActionResult(statusLabel));
        }

        var on = request.IsOn;
        if (request.Key != SettingsControls.AllowLanMobile)
        {
            Func<IDeviceLink, Task> change = request.Key switch
            {
                SettingsControls.AllowClientCodeSandbox => link => link.SetAllowClientCodeSandbox(on),
                SettingsControls.AllowWindowsFolderGateway => link => link.SetAllowWindowsFolderGateway(on),
                SettingsControls.AllowConsole => link => link.SetAllowConsole(on),
                _ => link => link.SetAllowConnectedEngineering(on),
            };
            if (await TryCallDeviceLinkAsync(turn, change) is { } refused) { return (state, SettingsActionResult.Refused(refused)); }
        }

        if (turn.OptionalNeuron<IDeviceAuthority>(IDeviceAuthority.DefaultKey) is { } authority)
        {
            try
            {
                await authority.SetConsent(request.Key, on);
            }
            catch (UnauthorizedAccessException refused)
            {
                turn.Log.LogWarning(refused, "The device consent authority refused a change from Settings.");
                return (state, SettingsActionResult.Refused(ConsentRefusal));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                turn.Log.LogWarning(ex, "Could not persist device consent {Key} in IDeviceAuthority.", request.Key);
                const string notSaved = "Not saved: your device consent could not be written to this brain.";
                return (state, SettingsActionResult.Refused(new Rejected("settings.set-device-consent", ["persistence-failed"], [notSaved])));
            }
        }

        var nextDevices = state.Devices.WithConsent(request.Key, on);
        var nextModels = request.Key == SettingsControls.AllowClientCodeSandbox ? state.Models with { AllowClientCodeSandbox = on } : state.Models;

        switch (request.Key)
        {
            case SettingsControls.AllowClientCodeSandbox: codeSandboxConsent?.Set(on); break;
            case SettingsControls.AllowWindowsFolderGateway: resourceConsent?.SetAllowWindowsFolderGateway(on); break;
            case SettingsControls.AllowConsole: resourceConsent?.SetAllowConsole(on); break;
            case SettingsControls.AllowLanMobile:
                try
                {
                    var home = configuration?[IntoChatOSNames.HomeKey]
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
                    DesktopNetworkSettings.Write(Path.Combine(home, "run"), new DesktopNetworkSettings(AllowLanMobile: on));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping desktop network settings persistence."); }
                break;
            default: engineeringConsent?.SetAllowConnectedEngineering(on); break;
        }

        return (state with { Devices = nextDevices, Models = nextModels }, new SettingsActionResult(statusLabel));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> UpdateGpuSharePolicyAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsUpdateGpuSharePolicy request)
    {
        if (turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is not { } computeNode)
        {
            return FailPairing(state, "ComputeFabric neuron is unavailable in this host.");
        }

        try
        {
            var currentPolicy = state.Devices.ComputeFabric?.SharePolicy ?? new GpuSharePolicy(true, false);
            var updatedPolicy = currentPolicy with
            {
                AllowPersonalPairCluster = request.AllowPair,
                AllowMeshFriendLending = request.AllowMeshFriends,
                MinBatteryPercentOnUnplugged = request.MinBatteryPercent,
                MaxGpuTemperatureCelsius = request.MaxTempC,
                PauseDuringOwnerVoiceCall = request.PauseDuringVoiceCall,
            };
            var snapshot = await computeNode.UpdateSharePolicy(updatedPolicy);
            return (
                state with { Devices = state.Devices with { ComputeFabric = snapshot } },
                new SettingsActionResult("Updated Sovereign GPU sharing policy."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StartNvidiaPairPinAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsStartNvidiaPairPin request)
    {
        if (turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is not { } computeNode)
        {
            return FailPairing(state, "ComputeFabric neuron is unavailable in this host.");
        }

        try
        {
            var label = string.IsNullOrWhiteSpace(request.ClusterLabel) ? "Personal RTX Cluster" : request.ClusterLabel.Trim();
            var ticket = await computeNode.StartNvidiaPairPinPairing(label);
            var nextDevices = state.Devices with
            {
                ActivePairPinTicket = ticket,
                DevicePairingFeedback = $"Generated NVIDIA PAIR 6-digit PIN ({ticket.SixDigitPin}) valid for 5 minutes on wg-personal0.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult("Started NVIDIA PAIR 6-digit PIN pairing."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> CompleteNvidiaPairPinAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsCompleteNvidiaPairPin request)
    {
        if (turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is not { } computeNode)
        {
            return FailPairing(state, "ComputeFabric neuron is unavailable in this host.");
        }

        try
        {
            var snapshot = await computeNode.CompleteNvidiaPairPinPairing(request.PeerEndpoint, request.SixDigitPin);
            var nextDevices = state.Devices with
            {
                ComputeFabric = snapshot,
                ActivePairPinTicket = null,
                DevicePairingFeedback = $"Paired personal GPU node at {request.PeerEndpoint}.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult("Completed NVIDIA PAIR cluster pairing."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Security.Cryptography.CryptographicException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RemoveNvidiaPairNodeAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsRemoveNvidiaPairNode request)
    {
        if (turn.OptionalNeuron<IComputeNode>(IComputeNode.DefaultKey) is not { } computeNode)
        {
            return FailPairing(state, "ComputeFabric neuron is unavailable in this host.");
        }

        try
        {
            var snapshot = await computeNode.RemovePairedNode(request.NodeId);
            return (
                state with { Devices = state.Devices with { ComputeFabric = snapshot } },
                new SettingsActionResult($"Removed paired GPU node '{request.NodeId}'."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RevokeMeshPeerAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsRevokeMeshPeer request)
    {
        if (turn.OptionalNeuron<IMesh>(IMesh.DefaultKey) is not { } mesh)
        {
            return FailPairing(state, "Sovereign Mesh neuron is unavailable in this host.");
        }

        try
        {
            var meshSnap = await mesh.RevokePeer(request.PeerId);
            return (
                state with { Devices = state.Devices with { MeshStatus = meshSnap } },
                new SettingsActionResult($"Revoked Mesh peer '{request.PeerId}' (epoch {meshSnap.RevocationEpoch})."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> CheckSystemUpdateAsync(
        SettingsTurn turn,
        SettingsAppState state)
    {
        if (turn.OptionalNeuron<ISystemUpdate>(ISystemUpdate.DefaultKey) is not { } sysUpdate)
        {
            return FailPairing(state, "SystemLifecycle update neuron is unavailable in this host.");
        }

        try
        {
            var snap = await sysUpdate.CheckForUpdate();
            return (
                state with { Devices = state.Devices with { SystemUpdate = snap } },
                new SettingsActionResult(snap.AvailableRelease is { } rel
                    ? $"Found verified Sovereign OS update v{rel.Version}."
                    : $"Sovereign OS v{snap.CurrentVersion} is up to date."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> StageSystemUpdateAsync(
        SettingsTurn turn,
        SettingsAppState state)
    {
        if (turn.OptionalNeuron<ISystemUpdate>(ISystemUpdate.DefaultKey) is not { } sysUpdate)
        {
            return FailPairing(state, "SystemLifecycle update neuron is unavailable in this host.");
        }

        try
        {
            var snap = await sysUpdate.StageUpdate();
            return (
                state with { Devices = state.Devices with { SystemUpdate = snap } },
                new SettingsActionResult($"Staged Sovereign OS v{snap.StagedSlotVersion} with verified dm-verity root."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException or ArgumentException or IOException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RebootIntoUpdateAsync(
        SettingsTurn turn,
        SettingsAppState state)
    {
        if (turn.OptionalNeuron<ISystemUpdate>(ISystemUpdate.DefaultKey) is not { } sysUpdate)
        {
            return FailPairing(state, "SystemLifecycle update neuron is unavailable in this host.");
        }

        try
        {
            await sysUpdate.RebootIntoStagedUpdate();
            return (state, new SettingsActionResult("Rebooting into verified Sovereign OS update in 3s…"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RunSiliconSelfTestAsync(
        SettingsTurn turn,
        SettingsAppState state)
    {
        if (turn.OptionalNeuron<ISystemUpdate>(ISystemUpdate.DefaultKey) is not { } sysUpdate)
        {
            return FailPairing(state, "SystemLifecycle update neuron is unavailable in this host.");
        }

        try
        {
            var report = await sysUpdate.RunSiliconSelfTest();
            return (
                state with { Devices = state.Devices with { SiliconSelfTest = report } },
                new SettingsActionResult($"Silicon self-test passed ({report.OpenWanTcpPortsCount} open WAN TCP ports, {report.PanelRefreshRateHz}Hz)."));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> GenerateSovereignMeshInviteAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsGenerateSovereignMeshInvite request)
    {
        try
        {
            var brainId = turn.BrainId is { Value.Length: > 0 } b ? b.Value : IntoChatOSNames.DefaultOwnerBrainId;
            using var signingKey = meshTrustStore?.ExportLocalSigningKeyCopy()
                ?? System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
            var wgPubBase64 = tunnelSupervisor?.LocalWireGuardPublicKeyBase64
                ?? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

            var hints = new List<string> { "https://127.0.0.1:7443" };
            if (stunPuncher is not null)
            {
                var reflexive = await stunPuncher.DiscoverReflexiveEndpointAsync(timeout: TimeSpan.FromMilliseconds(500));
                if (reflexive is not null)
                {
                    hints.Insert(0, $"https://{reflexive.Address}:7443");
                    hints.Add($"wg://{reflexive}");
                }
            }

            var displayName = string.IsNullOrWhiteSpace(request.DisplayName) ? Environment.MachineName : request.DisplayName.Trim();
            var card = new SovereignPeerCard(
                BrainId: brainId,
                DisplayName: displayName,
                PeerSigningSpkiBase64: Convert.ToBase64String(signingKey.ExportSubjectPublicKeyInfo()),
                WireGuardCurve25519PublicKeyBase64: wgPubBase64,
                EndpointHints: [.. hints],
                IssuedAtUtc: turn.Time.GetUtcNow());

            var uri = SovereignPeerInviteUri.Encode(card, signingKey);
            var qrSvg = SovereignPeerInviteUri.RenderQrSvg(uri, pixelsPerModule: 4);
            var nextDevices = state.Devices with
            {
                SovereignPeerInviteUri = uri,
                SovereignPeerInviteQrSvg = qrSvg,
                DevicePairingFeedback = "Generated Tailscale-free Sovereign Mesh pairing invite (intochat://peer/v1).",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult("Generated Sovereign Mesh pairing invite."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Security.Cryptography.CryptographicException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> AcceptSovereignMeshInviteAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsAcceptSovereignMeshInvite request)
    {
        if (!SovereignPeerInviteUri.TryDecodeAndVerify(request.InviteUri, out var card) || card is null)
        {
            return FailPairing(state, "Invalid or tampered Sovereign Mesh invite URI (expected intochat://peer/v1?…).");
        }

        if (turn.OptionalNeuron<IMesh>(IMesh.DefaultKey) is not { } mesh)
        {
            return FailPairing(state, "Sovereign Mesh neuron is unavailable in this host.");
        }

        try
        {
            var httpsHint = card.EndpointHints
                .FirstOrDefault(static h => Uri.TryCreate(h, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                ?? "https://127.0.0.1:7443";
            var wgHint = card.EndpointHints
                .FirstOrDefault(static h => h.StartsWith("wg://", StringComparison.OrdinalIgnoreCase))?["wg://".Length..];

            var target = new MeshPeerTarget(
                PeerId: card.BrainId,
                EndpointUri: httpsHint,
                PeerSigningSpkiBase64: card.PeerSigningSpkiBase64,
                AllowedScopes:
                [
                    DigitalBrain.Capabilities.Mesh.MeshScopes.ShardReadWrite,
                    DigitalBrain.Capabilities.Mesh.MeshScopes.ShardRead,
                    DigitalBrain.Capabilities.Mesh.MeshScopes.EnvelopeRelay,
                    DigitalBrain.Capabilities.Mesh.MeshScopes.OwnerEdgeTunnel,
                ],
                MaxStorageBytes: 10L * 1024 * 1024 * 1024,
                MaxRequestsPerMinute: 240,
                WireGuardPublicKeyBase64: card.WireGuardCurve25519PublicKeyBase64,
                WireGuardEndpointHint: wgHint);

            var snap = await mesh.RegisterPeer(target);
            var tunnelSnap = tunnelSupervisor is not null
                ? await tunnelSupervisor.ReconcilePeersAsync(snap.Peers, probeStun: false)
                : state.Devices.MeshTunnelStatus;

            var nextDevices = state.Devices with
            {
                MeshStatus = snap,
                MeshTunnelStatus = tunnelSnap,
                DevicePairingFeedback = $"Paired Sovereign Mesh peer '{card.DisplayName}' ({card.BrainId}) without Tailscale.",
                DevicePairingFeedbackIsError = false,
            };
            return (state with { Devices = nextDevices }, new SettingsActionResult($"Paired Sovereign Mesh peer '{card.BrainId}'."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> ConfigureIntoChatCloudModeAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsConfigureIntoChatCloudMode request)
    {
        if (turn.OptionalNeuron<IIntoChatCloud>(IIntoChatCloud.DefaultKey) is not { } cloudVfs)
        {
            var fallbackSnap = (state.Devices.IntoChatCloud ?? new IntoChatCloudSnapshot(
                request.Mode,
                request.ReplicaPolicy,
                LocalUsedBytes: 0,
                LocalQuotaBytes: 1024L * 1024 * 1024,
                IndexedItemCount: 0,
                PairedMeshDeviceCount: state.Devices.MeshStatus?.Peers.Length ?? 0,
                Backends: [])) with
            {
                Mode = request.Mode,
                ReplicaPolicy = request.ReplicaPolicy,
            };
            return (
                state with { Devices = state.Devices with { IntoChatCloud = fallbackSnap } },
                new SettingsActionResult($"Configured IntoChat Cloud VFS: {request.Mode} ({request.ReplicaPolicy})."));
        }

        try
        {
            var snapshot = await cloudVfs.ConfigureMode(request.Mode, request.ReplicaPolicy, request.CacheLimitBytes);
            return (
                state with { Devices = state.Devices with { IntoChatCloud = snapshot } },
                new SettingsActionResult($"Configured IntoChat Cloud VFS: {snapshot.Mode} ({snapshot.ReplicaPolicy})."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SyncIntoChatCloudAsync(
        SettingsTurn turn,
        SettingsAppState state,
        SettingsSyncIntoChatCloud request)
    {
        if (turn.OptionalNeuron<IIntoChatCloud>(IIntoChatCloud.DefaultKey) is not { } cloudVfs)
        {
            return (state, new SettingsActionResult("IntoChat Cloud VFS neuron is unavailable in this host."));
        }

        try
        {
            var synced = await cloudVfs.SyncNow(request.BackendId);
            var snapshot = await cloudVfs.Status();
            return (
                state with { Devices = state.Devices with { IntoChatCloud = snapshot } },
                new SettingsActionResult($"Synced {synced} item(s) across IntoChat Cloud VFS."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            return FailPairing(state, ex.Message);
        }
    }

    public static string? FormField(IReadOnlyDictionary<string, string>? values, string field)
        => values is not null && values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private static (SettingsAppState Next, SettingsActionResult Outcome) FailPairing(
        SettingsAppState state, string feedback, string? status = null, bool clearPending = false)
        => (state with { Devices = state.Devices.WithFeedback(feedback, isError: true, clearPending: clearPending) }, new SettingsActionResult(status ?? feedback));

    private static async Task<Rejected?> TryCallDeviceLinkAsync(SettingsTurn turn, Func<IDeviceLink, Task> action)
    {
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return null; }
        try { await action(link); return null; }
        catch (UnauthorizedAccessException refused) { turn.Log.LogWarning(refused, "The device link refused a change from Settings."); return ConsentRefusal; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IDeviceLink call in minimal host."); return null; }
    }

    private bool ResolveIsCloudTopology(DevicesSettingsState devices)
    {
        var raw = configuration?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw)
            ? devices.IsCloudTopology
            : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
    }

    private string ResolveCloudLinkUrl(DevicesSettingsState devices, string? overrideUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl) && DeviceEnrollUri.TryParseServer(overrideUrl, out var parsedOverride, out _))
        {
            return parsedOverride!.AbsoluteUri.TrimEnd('/');
        }
        var configured = configuration?["IntoChatOS:CloudUrl"] ?? configuration?["IntoChatOS:PublicUrl"] ?? devices.CloudLinkUrl;
        return DeviceEnrollUri.TryParseServer(configured, out var parsedConfig, out _)
            ? parsedConfig!.AbsoluteUri.TrimEnd('/')
            : DeviceEnrollUri.DefaultCloudUrl;
    }
}
