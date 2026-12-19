using DigitalBrain.Rules;
using IntoChat.ComputeFabric;
using IntoChat.Mesh;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Identity.Contracts.Devices;
using IntoChat.OS.Modules.Infrastructure.Cloud;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed partial class DevicesSettingsDomain(
    IConfiguration? configuration = null,
    IPendingDeviceEnrollmentStore? pendingStore = null,
    IConnectedComputeRouter? computeRouter = null,
    IClientCodeSandboxConsent? codeSandboxConsent = null,
    IClientResourceConsent? resourceConsent = null,
    IClientEngineeringConsent? engineeringConsent = null,
    Action<Uri>? openBrowser = null,
    IHostHardwareStatusPort? hostPort = null,
    IMeshSettingsPort? meshPort = null)
{
    internal const string ConsentRefused = "Only the brain's owner, signed in on this PC, can change what this PC lends the brain.";
    internal static Rejected ConsentRefusal => new("settings.set-device-consent", ["device-link.owner-only"], [ConsentRefused]);

    public async Task<DevicesSettingsState> HydrateAsync(SettingsTurn turn, DevicesSettingsState current, UserSettingsState? user)
    {
        var isCloud = ResolveIsCloudTopology(current);
        var pending = !isCloud ? pendingStore?.Current : null;
        var next = current with
        {
            IsCloudTopology = isCloud,
            CloudLinkUrl = ResolveCloudLinkUrl(current),
            Variables = user?.Variables ?? current.Variables ?? [],
            PendingEnrollmentServerOrigin = pending?.ServerOrigin.GetLeftPart(UriPartial.Authority),
            PendingEnrollmentExpiresAt = pending?.ExpiresAt,
        };

        if (!isCloud && await turn.ReadOptionalAsync<IDeviceLink, LinkStatus>("device-link", static l => l.Status(), "IDeviceLink.Status") is { } linkStatus)
        {
            next = next.ApplyLinkStatus(linkStatus);
        }

        if (await turn.ReadOptionalAsync<IDeviceAuthority, DeviceConsentState>(IDeviceAuthority.DefaultKey, static a => a.Read(), "IDeviceAuthority.Read") is { } auth)
        {
            next = next.ApplyAuthorityConsent(auth);
        }

        next = await HydrateMeshAndFabricAsync(turn, next, isCloud);
        return isCloud ? await HydrateEnrolledDevicesAsync(turn, next) : next;
    }

    private async Task<DevicesSettingsState> HydrateMeshAndFabricAsync(SettingsTurn turn, DevicesSettingsState next, bool isCloud)
    {
        if (!isCloud && await turn.ReadOptionalAsync<IComputeNode, ComputeFabricSnapshot>(IComputeNode.DefaultKey, static c => c.Read(), "IComputeNode.Read") is { } fabric)
        {
            next = next with { ComputeFabric = fabric };
        }

        if (!isCloud && await turn.ReadOptionalAsync<IMesh, MeshStatusSnapshot>(IMesh.DefaultKey, static m => m.Status(), "IMesh.Status") is { } meshSnap)
        {
            next = next with
            {
                MeshStatus = meshSnap,
                MeshTunnelStatus = meshPort is not null ? await meshPort.ReconcilePeersAsync(meshSnap.Peers, probeStun: false) : next.MeshTunnelStatus,
            };
        }
        else if (meshPort is not null)
        {
            next = next with { MeshTunnelStatus = meshPort.GetTunnelStatus() };
        }

        if (await turn.ReadOptionalAsync<IIntoChatCloud, IntoChatCloudSnapshot>(IIntoChatCloud.DefaultKey, static c => c.Status(), "IIntoChatCloud.Status") is { } cloudSnap)
        {
            next = next with { IntoChatCloud = cloudSnap };
        }

        if (!isCloud && hostPort is { IsSystemUpdateAvailable: true } && await hostPort.GetSystemUpdateStatusAsync() is { } sysSnap)
        {
            next = next with { SystemUpdate = sysSnap };
        }

        return next;
    }

    private async Task<DevicesSettingsState> HydrateEnrolledDevicesAsync(SettingsTurn turn, DevicesSettingsState next)
    {
        if (await turn.ReadOptionalAsync<IDeviceEnrollment, EnrolledDevice[]>("device-enrollment", static e => e.List(), "IDeviceEnrollment.List") is not { } enrolled)
        {
            return next;
        }

        var liveNodes = computeRouter is not null && turn.BrainId is { Value.Length: > 0 } brain
            ? await computeRouter.ListNodesAsync(brain) : [];
        var byMachine = liveNodes.ToDictionary(static n => n.MachineId, StringComparer.Ordinal);
        return next with
        {
            EnrolledDevices =
            [
                .. enrolled.Select(d =>
                {
                    byMachine.TryGetValue(d.MachineId, out var live);
                    return new SettingsEnrolledDeviceRow(
                        d.MachineId, string.IsNullOrWhiteSpace(d.Name) ? d.MachineId : d.Name,
                        !d.Revoked && live is { Status: ComputeNodeStatus.Online }, d.Revoked, d.EnrolledAt,
                        live?.LastHeartbeatAt, live?.AdvertisedCapabilities ?? [], live?.ConsentedFolderLabels ?? []);
                }),
            ],
        };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RefreshAsync(SettingsTurn turn, SettingsAppState state)
        => (state with { Devices = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync()) }, new SettingsActionResult("Devices"));

    public (SettingsAppState Next, SettingsActionResult Outcome) LaunchBrowserPairing(SettingsTurn turn, SettingsAppState state, SettingsLaunchBrowserPairing request)
    {
        var cloudBase = ResolveCloudLinkUrl(state.Devices, request.CloudUrl);
        if (!DeviceEnrollUri.TryParseServer(cloudBase, out var serverUri, out var error)) { return FailPairing(state, error ?? "Cloud URL is invalid."); }
        var target = DeviceEnrollUri.BuildBrowserLinkUrl(serverUri);
        if (openBrowser is not null)
        {
            try
            {
                openBrowser(target);
                return (state with { Devices = state.Devices with { CloudLinkUrl = cloudBase, DevicePairingFeedback = $"Opened {target.AbsoluteUri} in your browser. Complete sign-in to pair this PC.", DevicePairingFeedbackIsError = false } },
                    new SettingsActionResult("Opened browser pairing flow."));
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogWarning(ex, "Could not launch browser for cloud pairing at {Url}.", target.AbsoluteUri); }
        }

        return (state with { Devices = state.Devices with { CloudLinkUrl = cloudBase, DevicePairingFeedback = $"Open {target.AbsoluteUri} in your browser to sign in and pair this PC.", DevicePairingFeedbackIsError = false } },
            new SettingsActionResult("Ready to pair in browser."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> PairDeviceAsync(SettingsTurn turn, SettingsAppState state, SettingsPairDevice request)
    {
        var rawServer = string.IsNullOrWhiteSpace(request.Server) ? ResolveCloudLinkUrl(state.Devices) : request.Server;
        if (!DeviceEnrollUri.TryParseServer(rawServer, out var serverUri, out var serverError)) { return FailPairing(state, serverError ?? "Invalid server URL."); }
        if (!DeviceEnrollUri.ValidateCode(request.Code, out var parsedCode, out var codeError)) { return FailPairing(state, codeError ?? "Invalid pairing code."); }
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable."); }

        try
        {
            var nextDevices = state.Devices.ApplyLinkStatus(await link.Join(serverUri!, parsedCode)) with { ShowManualPairingForm = false, DevicePairingFeedback = $"Linked to {serverUri!.Host}.", DevicePairingFeedbackIsError = false };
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
        if (pendingStore is null || !pendingStore.TryConsume(out var serverUri, out var parsedCode) || serverUri is null) { return FailPairing(state, "No pending link request to confirm.", clearPending: true); }
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable.", clearPending: true); }
        try
        {
            var nextDevices = state.Devices.ApplyLinkStatus(await link.Join(serverUri, parsedCode)) with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, ShowManualPairingForm = false, DevicePairingFeedback = $"Linked to {serverUri.GetLeftPart(UriPartial.Authority)}.", DevicePairingFeedbackIsError = false };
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
        return (state with { Devices = state.Devices.WithFeedback("Cancelled pending link request.", isError: false, clearPending: true) }, new SettingsActionResult("Cancelled pending link request."));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> DisconnectDeviceAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IDeviceLink>("device-link") is not { } link) { return FailPairing(state, "Device link service is unavailable in this host.", "Device link service is unavailable."); }
        try
        {
            await link.Leave();
            return (state with { Devices = state.Devices.ApplyLinkStatus(await link.Status()).WithFeedback("Disconnected this PC from IntoChat Cloud.") }, new SettingsActionResult("Disconnected this PC."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            turn.Log.LogWarning(ex, "Disconnecting device link failed in Settings.");
            return FailPairing(state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> MintEnrollmentCodeAsync(SettingsTurn turn, SettingsAppState state, SettingsMintEnrollmentCode request)
    {
        if (turn.OptionalNeuron<IDeviceEnrollment>("device-enrollment") is not { } enrollment) { return FailPairing(state, "Device enrollment is unavailable in this host.", "Device enrollment is unavailable."); }
        try
        {
            var code = await enrollment.Mint();
            var refreshed = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync());
            var uri = DeviceEnrollUri.Build(new Uri(ResolveCloudLinkUrl(state.Devices, request.ServerUrl), UriKind.Absolute), code).OriginalString;
            return (state with { Devices = refreshed with { MintedEnrollmentCode = code.Value, MintedEnrollmentExpiresAt = turn.Time.GetUtcNow() + Code.Validity, MintedEnrollmentHandoffUri = uri, DevicePairingFeedback = "Generated a single-use pairing code.", DevicePairingFeedbackIsError = false } },
                new SettingsActionResult("Generated device pairing code."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException) { return FailPairing(state, ex.Message); }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> RevokeEnrolledDeviceAsync(SettingsTurn turn, SettingsAppState state, SettingsRevokeEnrolledDevice request)
    {
        if (string.IsNullOrWhiteSpace(request.MachineId)) { return (state, new SettingsActionResult("No machine id specified.")); }
        if (turn.OptionalNeuron<IDeviceEnrollment>("device-enrollment") is not { } enrollment) { return FailPairing(state, "Device enrollment is unavailable in this host.", "Device enrollment is unavailable."); }
        try
        {
            var machineId = request.MachineId.Trim();
            await enrollment.Revoke(machineId);
            if (computeRouter is not null && turn.BrainId is { Value.Length: > 0 } brain) { await computeRouter.MarkOfflineAsync(brain, machineId); }
            var refreshed = await HydrateAsync(turn, state.Devices, await turn.TryReadUserSettingsAsync());
            var msg = $"Revoked device '{machineId}'.";
            return (state with { Devices = refreshed.WithFeedback(msg) }, new SettingsActionResult(msg));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException) { return FailPairing(state, ex.Message); }
    }
}
