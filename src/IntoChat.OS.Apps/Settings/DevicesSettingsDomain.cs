/*
# DevicesSettingsDomain
Bounded Connected Devices, 1-click cloud pairing, enrolled device management, and PC resource consent domain slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public sealed record DevicesSettingsState(
    bool IsCloudTopology = false,
    string CloudLinkUrl = DeviceEnrollUri.DefaultCloudUrl,
    LinkState DeviceLinkState = LinkState.NotJoined,
    string? DeviceLinkServer = null,
    string? DeviceLinkCircleId = null,
    DateTimeOffset? DeviceLinkLastContactedAt = null,
    string[]? DeviceLinkCapabilities = null,
    bool AllowClientCodeSandbox = false,
    bool AllowWindowsFolderGateway = false,
    bool AllowConsole = false,
    bool AllowConnectedEngineering = false,
    bool AllowLanMobile = false,
    bool ShowManualPairingForm = false,
    string? DevicePairingFeedback = null,
    bool DevicePairingFeedbackIsError = false,
    SettingsEnrolledDeviceRow[]? EnrolledDevices = null,
    IReadOnlyList<UserVariableEntry>? Variables = null)
{
    public DevicesSettingsState()
        : this(AllowClientCodeSandbox: ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform())
    {
    }

    [JsonIgnore] public string? MintedEnrollmentCode { get; init; }
    [JsonIgnore] public DateTimeOffset? MintedEnrollmentExpiresAt { get; init; }
    [JsonIgnore] public string? MintedEnrollmentHandoffUri { get; init; }
    [JsonIgnore] public string? PendingEnrollmentServerOrigin { get; init; }
    [JsonIgnore] public DateTimeOffset? PendingEnrollmentExpiresAt { get; init; }

    public DevicesSettingsState ToggleManualPairing() => this with
    {
        ShowManualPairingForm = !ShowManualPairingForm,
        DevicePairingFeedback = null,
        DevicePairingFeedbackIsError = false,
    };

    [IgnoreExplore]
    public DevicesSettingsState WithFeedback(string feedback, bool isError = false, bool clearPending = false)
        => clearPending
            ? this with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = isError }
            : this with { DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = isError };

    [IgnoreExplore]
    public bool? GetConsent(string key, bool inModels, ModelsBillingSettingsState models) => key switch
    {
        SettingsControls.AllowClientCodeSandbox => inModels ? models.AllowClientCodeSandbox : AllowClientCodeSandbox,
        SettingsControls.AllowWindowsFolderGateway => AllowWindowsFolderGateway,
        SettingsControls.AllowConsole => AllowConsole,
        SettingsControls.AllowConnectedEngineering => AllowConnectedEngineering,
        SettingsControls.AllowLanMobile => AllowLanMobile,
        _ => null,
    };

    [IgnoreExplore]
    public DevicesSettingsState WithConsent(string key, bool isOn) => key switch
    {
        SettingsControls.AllowClientCodeSandbox => this with { AllowClientCodeSandbox = isOn },
        SettingsControls.AllowWindowsFolderGateway => this with { AllowWindowsFolderGateway = isOn },
        SettingsControls.AllowConsole => this with { AllowConsole = isOn },
        SettingsControls.AllowLanMobile => this with { AllowLanMobile = isOn },
        _ => this with { AllowConnectedEngineering = isOn },
    };

    [IgnoreExplore]
    public DevicesSettingsState ApplyLinkStatus(LinkStatus status, bool preserveStoredToggles = false)
    {
        var vars = Variables ?? [];
        bool HasVar(string k) => preserveStoredToggles && vars.Any(v => string.Equals(v.Key, k, StringComparison.Ordinal));
        return this with
        {
            DeviceLinkState = status.State,
            DeviceLinkServer = status.Server?.AbsoluteUri.TrimEnd('/'),
            DeviceLinkCircleId = status.CircleId,
            DeviceLinkLastContactedAt = status.LastContactedAt,
            DeviceLinkCapabilities = status.AdvertisedCapabilities ?? [],
            AllowClientCodeSandbox = HasVar(ClientComputeConsentPolicy.SettingsVariableKey) ? AllowClientCodeSandbox : status.AllowClientCodeSandbox,
            AllowWindowsFolderGateway = HasVar(ClientComputeConsentPolicy.AllowWindowsFolderGatewayVariableKey) ? AllowWindowsFolderGateway : status.AllowWindowsFolderGateway,
            AllowConsole = HasVar(ClientComputeConsentPolicy.AllowConsoleVariableKey) ? AllowConsole : status.AllowConsole,
            AllowConnectedEngineering = HasVar(ClientComputeConsentPolicy.AllowConnectedEngineeringVariableKey) ? AllowConnectedEngineering : status.AllowConnectedEngineering,
        };
    }
}

public sealed class DevicesSettingsDomain(
    IConfiguration? configuration = null,
    IPendingDeviceEnrollmentStore? pendingStore = null,
    IConnectedComputeRouter? computeRouter = null,
    IClientCodeSandboxConsent? codeSandboxConsent = null,
    IClientResourceConsent? resourceConsent = null,
    IClientEngineeringConsent? engineeringConsent = null,
    Action<Uri>? openBrowser = null)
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

        if (!isCloud && turn.OptionalNeuron<IDeviceLink>("device-link") is { } link)
        {
            try { next = next.ApplyLinkStatus(await link.Status(), preserveStoredToggles: true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Skipping IDeviceLink.Status."); }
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

        await turn.TrySetToggleVariableAsync(request.Key, on);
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
