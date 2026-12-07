/*
# SettingsApp.Devices
Bounded Connected Devices, 1-click cloud pairing, enrolled device management, and PC resource consent slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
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

public sealed partial class SettingsApp
{
    internal const string ConsentRefused = "Only the brain's owner, signed in on this PC, can change what this PC lends the brain.";
    internal static Rejected ConsentRefusal => new("settings.set-device-consent", ["device-link.owner-only"], [ConsentRefused]);

    private IDeviceLink? DeviceLink => OptionalNeuron<IDeviceLink>("device-link");
    private IDeviceEnrollment? DeviceEnrollment => OptionalNeuron<IDeviceEnrollment>("device-enrollment");

    private Task FailDevicesPairingAsync(string feedback, string? status = null, bool clearPending = false)
    {
        var devices = clearPending
            ? State.Devices with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = true }
            : State.Devices with { DevicePairingFeedback = feedback, DevicePairingFeedbackIsError = true };
        return ApplyOutcomeAsync(State with { Devices = devices }, new SettingsActionResult(status ?? feedback));
    }

    [On]
    public async Task RefreshDevices(SettingsRefreshDevices _)
    {
        var refreshed = await HydrateDevicesSliceAsync(State.Devices, await TryReadUserSettingsAsync());
        await ApplyOutcomeAsync(State with { Devices = refreshed }, new SettingsActionResult("Devices"));
    }

    [On]
    public Task SubmitPairing(SettingsSubmitPairing request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return PairDevice(new SettingsPairDevice(FormField(request.Values, "server"), FormField(request.Values, "code")));
    }

    [On]
    public async Task LaunchBrowserPairing(SettingsLaunchBrowserPairing request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cloudBase = ResolveCloudLinkUrl(request.CloudUrl);
        if (!DeviceEnrollUri.TryParseServer(cloudBase, out var serverUri, out var error))
        {
            await FailDevicesPairingAsync(error ?? "Cloud URL is invalid.");
            return;
        }

        var target = DeviceEnrollUri.BuildBrowserLinkUrl(serverUri);
        if (Service<Action<Uri>>() is { } openBrowser)
        {
            try
            {
                openBrowser(target);
                await ApplyOutcomeAsync(
                    State with
                    {
                        Devices = State.Devices with
                        {
                            CloudLinkUrl = cloudBase,
                            DevicePairingFeedback = $"Opened {target.AbsoluteUri} in your browser. Complete sign-in to pair this PC.",
                            DevicePairingFeedbackIsError = false,
                        },
                    },
                    new SettingsActionResult("Opened browser pairing flow."));
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning(ex, "Could not launch browser for cloud pairing at {Url}.", target.AbsoluteUri);
            }
        }

        var copyable = $"Open {target.AbsoluteUri} in your browser to sign in and pair this PC.";
        await ApplyOutcomeAsync(
            State with { Devices = State.Devices with { CloudLinkUrl = cloudBase, DevicePairingFeedback = copyable, DevicePairingFeedbackIsError = false } },
            new SettingsActionResult("Ready to pair in browser."));
    }

    [On]
    public Task ToggleManualPairing(SettingsToggleManualPairing _)
        => ApplyOutcomeAsync(State with { Devices = State.Devices.ToggleManualPairing() }, new SettingsActionResult("Toggled manual pairing."));

    [On]
    public async Task PairDevice(SettingsPairDevice request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rawServer = string.IsNullOrWhiteSpace(request.Server) ? ResolveCloudLinkUrl() : request.Server;
        if (!DeviceEnrollUri.TryParseServer(rawServer, out var serverUri, out var serverError)) { await FailDevicesPairingAsync(serverError ?? "Invalid server URL."); return; }
        if (!DeviceEnrollUri.ValidateCode(request.Code, out var parsedCode, out var codeError)) { await FailDevicesPairingAsync(codeError ?? "Invalid pairing code."); return; }
        if (DeviceLink is not { } link) { await FailDevicesPairingAsync("Device link service is unavailable in this host.", "Device link service is unavailable."); return; }

        try
        {
            var status = await link.Join(serverUri!, parsedCode);
            var nextDevices = State.Devices.ApplyLinkStatus(status) with
            {
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri!.Host}.",
                DevicePairingFeedbackIsError = false,
            };
            await ApplyOutcomeAsync(State with { Devices = nextDevices }, new SettingsActionResult($"Connected this PC to {serverUri.Host}."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Device pairing failed in Settings.");
            await FailDevicesPairingAsync(ex.Message);
        }
    }

    [On]
    public async Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment _)
    {
        var pendingStore = Service<IPendingDeviceEnrollmentStore>();
        if (pendingStore is null || !pendingStore.TryConsume(out var serverUri, out var parsedCode) || serverUri is null)
        {
            await FailDevicesPairingAsync("No pending link request to confirm.", clearPending: true);
            return;
        }
        if (DeviceLink is not { } link)
        {
            await FailDevicesPairingAsync("Device link service is unavailable in this host.", "Device link service is unavailable.", clearPending: true);
            return;
        }

        try
        {
            var status = await link.Join(serverUri, parsedCode);
            var nextDevices = State.Devices.ApplyLinkStatus(status) with
            {
                PendingEnrollmentServerOrigin = null,
                PendingEnrollmentExpiresAt = null,
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri.GetLeftPart(UriPartial.Authority)}.",
                DevicePairingFeedbackIsError = false,
            };
            await ApplyOutcomeAsync(State with { Devices = nextDevices }, new SettingsActionResult($"Connected this PC to {serverUri.Host}."));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Confirming pending device enrollment failed in Settings.");
            await FailDevicesPairingAsync(ex.Message, clearPending: true);
        }
    }

    [On]
    public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment _)
    {
        Service<IPendingDeviceEnrollmentStore>()?.Clear();
        const string msg = "Cancelled pending link request.";
        var devices = State.Devices with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = msg, DevicePairingFeedbackIsError = false };
        return ApplyOutcomeAsync(State with { Devices = devices }, new SettingsActionResult(msg));
    }

    [On]
    public async Task DisconnectDevice(SettingsDisconnectDevice _)
    {
        if (DeviceLink is not { } link) { await FailDevicesPairingAsync("Device link service is unavailable in this host.", "Device link service is unavailable."); return; }
        try
        {
            await link.Leave();
            var status = await link.Status();
            var nextDevices = State.Devices.ApplyLinkStatus(status) with { DevicePairingFeedback = "Disconnected this PC from IntoChat Cloud.", DevicePairingFeedbackIsError = false };
            await ApplyOutcomeAsync(State with { Devices = nextDevices }, new SettingsActionResult("Disconnected this PC."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Disconnecting device link failed in Settings.");
            await FailDevicesPairingAsync(ex.Message);
        }
    }

    [On]
    public async Task MintEnrollmentCode(SettingsMintEnrollmentCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (DeviceEnrollment is not { } enrollment) { await FailDevicesPairingAsync("Device enrollment is unavailable in this host.", "Device enrollment is unavailable."); return; }

        try
        {
            var code = await enrollment.Mint();
            var expiresAt = Context.Time.GetUtcNow() + Code.Validity;
            var handoffUri = DeviceEnrollUri.Build(new Uri(ResolveCloudLinkUrl(request.ServerUrl), UriKind.Absolute), code).OriginalString;
            var refreshed = await HydrateDevicesSliceAsync(State.Devices, await TryReadUserSettingsAsync());
            var nextDevices = refreshed with
            {
                MintedEnrollmentCode = code.Value,
                MintedEnrollmentExpiresAt = expiresAt,
                MintedEnrollmentHandoffUri = handoffUri,
                DevicePairingFeedback = "Generated a single-use pairing code.",
                DevicePairingFeedbackIsError = false,
            };
            await ApplyOutcomeAsync(State with { Devices = nextDevices }, new SettingsActionResult("Generated device pairing code."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await FailDevicesPairingAsync(ex.Message);
        }
    }

    [On]
    public async Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.MachineId)) { await ApplyOutcomeAsync(State, new SettingsActionResult("No machine id specified.")); return; }
        if (DeviceEnrollment is not { } enrollment) { await FailDevicesPairingAsync("Device enrollment is unavailable in this host.", "Device enrollment is unavailable."); return; }

        try
        {
            var machineId = request.MachineId.Trim();
            await enrollment.Revoke(machineId);
            if (Service<IConnectedComputeRouter>() is { } router && TryBrainOrNull() is { Value.Length: > 0 } brain) { await router.MarkOfflineAsync(brain, machineId); }
            var refreshed = await HydrateDevicesSliceAsync(State.Devices, await TryReadUserSettingsAsync());
            var msg = $"Revoked device '{machineId}'.";
            await ApplyOutcomeAsync(State with { Devices = refreshed with { DevicePairingFeedback = msg, DevicePairingFeedbackIsError = false } }, new SettingsActionResult(msg));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await FailDevicesPairingAsync(ex.Message);
        }
    }

    [On]
    public async Task SetDeviceConsent(SettingsSetDeviceConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var inModels = SubScreenOf(State.Section, State.SubPage) == "models";
        bool? current = request.Key switch
        {
            SettingsControls.AllowClientCodeSandbox => inModels ? State.Models.AllowClientCodeSandbox : State.Devices.AllowClientCodeSandbox,
            SettingsControls.AllowWindowsFolderGateway => State.Devices.AllowWindowsFolderGateway,
            SettingsControls.AllowConsole => State.Devices.AllowConsole,
            SettingsControls.AllowConnectedEngineering => State.Devices.AllowConnectedEngineering,
            SettingsControls.AllowLanMobile => State.Devices.AllowLanMobile,
            _ => null,
        };

        var vars = State.Devices.Variables ?? State.Models.Variables ?? (await TryReadUserSettingsAsync())?.Variables;
        var statusLabel = inModels ? "Settings · models" : "Devices";
        if (current is null || current == request.IsOn || SettingsRules.IsManaged(vars, request.Key))
        {
            await ApplyOutcomeAsync(State, new SettingsActionResult(statusLabel));
            return;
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
            if (await TryCallDeviceLinkAsync(change) is { } refused) { await RejectAsync(refused); return; }
        }

        await TrySetToggleVariableAsync(request.Key, on);

        var nextDevices = request.Key switch
        {
            SettingsControls.AllowClientCodeSandbox => State.Devices with { AllowClientCodeSandbox = on },
            SettingsControls.AllowWindowsFolderGateway => State.Devices with { AllowWindowsFolderGateway = on },
            SettingsControls.AllowConsole => State.Devices with { AllowConsole = on },
            SettingsControls.AllowLanMobile => State.Devices with { AllowLanMobile = on },
            _ => State.Devices with { AllowConnectedEngineering = on },
        };
        var nextModels = request.Key == SettingsControls.AllowClientCodeSandbox ? State.Models with { AllowClientCodeSandbox = on } : State.Models;

        switch (request.Key)
        {
            case SettingsControls.AllowClientCodeSandbox: Service<IClientCodeSandboxConsent>()?.Set(on); break;
            case SettingsControls.AllowWindowsFolderGateway: Service<IClientResourceConsent>()?.SetAllowWindowsFolderGateway(on); break;
            case SettingsControls.AllowConsole: Service<IClientResourceConsent>()?.SetAllowConsole(on); break;
            case SettingsControls.AllowLanMobile:
                try
                {
                    var home = Service<IConfiguration>()?[IntoChatOSNames.HomeKey]
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
                    IntoChat.OS.Contracts.DesktopNetworkSettings.Write(Path.Combine(home, "run"), new IntoChat.OS.Contracts.DesktopNetworkSettings(AllowLanMobile: on));
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping desktop network settings persistence."); }
                break;
            default: Service<IClientEngineeringConsent>()?.SetAllowConnectedEngineering(on); break;
        }

        await ApplyOutcomeAsync(State with { Devices = nextDevices, Models = nextModels }, new SettingsActionResult(statusLabel));
    }

    private async Task<DevicesSettingsState> HydrateDevicesSliceAsync(DevicesSettingsState current, UserSettingsState? user)
    {
        var isCloud = ResolveIsCloudTopology();
        var pending = !isCloud ? Service<IPendingDeviceEnrollmentStore>()?.Current : null;
        var vars = user?.Variables ?? current.Variables ?? [];

        var next = current with
        {
            IsCloudTopology = isCloud,
            CloudLinkUrl = ResolveCloudLinkUrl(),
            Variables = vars,
            AllowClientCodeSandbox = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.SettingsVariableKey, current.AllowClientCodeSandbox),
            AllowWindowsFolderGateway = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowWindowsFolderGatewayVariableKey, current.AllowWindowsFolderGateway),
            AllowConsole = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowConsoleVariableKey, current.AllowConsole),
            AllowConnectedEngineering = SettingsRules.ResolveStoredBool(vars, ClientComputeConsentPolicy.AllowConnectedEngineeringVariableKey, current.AllowConnectedEngineering),
            AllowLanMobile = SettingsRules.ResolveStoredBool(vars, SettingsControls.AllowLanMobileVariableKey, current.AllowLanMobile),
            PendingEnrollmentServerOrigin = pending?.ServerOrigin.GetLeftPart(UriPartial.Authority),
            PendingEnrollmentExpiresAt = pending?.ExpiresAt,
        };

        if (!isCloud && DeviceLink is { } link)
        {
            try { next = next.ApplyLinkStatus(await link.Status(), preserveStoredToggles: true); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceLink.Status."); }
        }

        if (isCloud && DeviceEnrollment is { } enrollment)
        {
            try
            {
                var enrolled = await enrollment.List();
                var router = Service<IConnectedComputeRouter>();
                var liveNodes = router is not null && TryBrainOrNull() is { Value.Length: > 0 } brain ? await router.ListNodesAsync(brain) : [];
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
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceEnrollment.List."); }
        }

        return next;
    }

    private async Task<Rejected?> TryCallDeviceLinkAsync(Func<IDeviceLink, Task> action)
    {
        if (DeviceLink is not { } link) { return null; }
        try { await action(link); return null; }
        catch (UnauthorizedAccessException refused) { Log.LogWarning(refused, "The device link refused a change from Settings."); return ConsentRefusal; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceLink call in minimal host."); return null; }
    }

    private bool ResolveIsCloudTopology()
    {
        var raw = Service<IConfiguration>()?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw)
            ? State.Devices.IsCloudTopology
            : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
    }

    private string ResolveCloudLinkUrl(string? overrideUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl) && DeviceEnrollUri.TryParseServer(overrideUrl, out var parsedOverride, out _))
        {
            return parsedOverride!.AbsoluteUri.TrimEnd('/');
        }
        var config = Service<IConfiguration>();
        var configured = config?["IntoChatOS:CloudUrl"] ?? config?["IntoChatOS:PublicUrl"] ?? State.Devices.CloudLinkUrl;
        return DeviceEnrollUri.TryParseServer(configured, out var parsedConfig, out _)
            ? parsedConfig!.AbsoluteUri.TrimEnd('/')
            : DeviceEnrollUri.DefaultCloudUrl;
    }

    private static string? FormField(IReadOnlyDictionary<string, string>? values, string field)
        => values is not null && values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}
