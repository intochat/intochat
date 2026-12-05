/*
# DevicesSettings
Sub-screen for local runtimes, paired PCs, consented folders, and local model management under System Settings.
*/
using DigitalBrain.Rules;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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

/// <summary>
/// Bounded-context Settings sub-screen for Connected Devices, 1-click cloud pairing,
/// enrolled device management, and PC resource consent toggles.
/// Screen-pure: delegates browser opening through injected <see cref="Action{T}"/> only.
/// </summary>
[Neuron("settings.devices")]
// The owner manages this brain's devices in person through this screen (as through SettingsApp): the device neurons admit
// only the owner present, so a hop through here keeps them present and anyone else stays delegated.
[DigitalBrain.Access.OwnerSurface]
public sealed class DevicesSettings : AggregateScreen<DevicesSettingsState>
{
    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    private IDeviceLink? DeviceLink => OptionalNeuron<IDeviceLink>("device-link");
    private IDeviceEnrollment? DeviceEnrollment => OptionalNeuron<IDeviceEnrollment>("device-enrollment");

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private IConfiguration? Configuration { get; }
    private IConnectedComputeRouter? ConnectedComputeRouter { get; }
    private IPendingDeviceEnrollmentStore? PendingEnrollmentStore { get; }
    private IClientCodeSandboxConsent? ClientComputeConsent { get; }
    private IClientResourceConsent? ClientResourceConsent { get; }
    private IClientEngineeringConsent? ClientEngineeringConsent { get; }
    private Action<Uri>? OpenBrowserAction { get; }

    public DevicesSettings() : this(null, null, null, null, null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public DevicesSettings(
        IConfiguration? configuration = null,
        IConnectedComputeRouter? connectedComputeRouter = null,
        IPendingDeviceEnrollmentStore? pendingEnrollmentStore = null,
        IClientCodeSandboxConsent? clientComputeConsent = null,
        IClientResourceConsent? clientResourceConsent = null,
        IClientEngineeringConsent? clientEngineeringConsent = null,
        Action<Uri>? openBrowserAction = null)
    {
        Configuration = configuration;
        ConnectedComputeRouter = connectedComputeRouter;
        PendingEnrollmentStore = pendingEnrollmentStore;
        ClientComputeConsent = clientComputeConsent;
        ClientResourceConsent = clientResourceConsent;
        ClientEngineeringConsent = clientEngineeringConsent;
        OpenBrowserAction = openBrowserAction;
    }

    protected override string Title => "Devices";

    private ILogger Log => GetLogger();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
    }

    public Task<DevicesSettingsState> ReadState() => Task.FromResult(State);

    public async Task<SettingsActionResult> Sync()
    {
        var next = await RefreshProjectionAsync(State);
        await Show(next);
        return new SettingsActionResult("Devices");
    }

    [On] public Task OnSync(SettingsSubScreenSync _) => Sync();
    [On] public Task OnRefreshDevices(SettingsRefreshDevices _) => Report(Sync());
    [On] public Task OnSetDeviceConsent(SettingsSetDeviceConsent request) => Report(SetDeviceConsent(request));
    [On] public Task OnSubmitPairing(SettingsSubmitPairing request) => Report(PairDevice(new SettingsPairDevice(Value(request.Values, "server"), Value(request.Values, "code"))));
    [On] public Task OnLaunchBrowserPairing(SettingsLaunchBrowserPairing request) => Report(LaunchBrowserPairing(request));
    [On] public Task OnToggleManualPairing(SettingsToggleManualPairing _) => Report(ToggleManualPairing());
    [On] public Task OnPairDevice(SettingsPairDevice request) => Report(PairDevice(request));
    [On] public Task OnDisconnectDevice(SettingsDisconnectDevice _) => Report(DisconnectDevice());
    [On] public Task OnMintEnrollmentCode(SettingsMintEnrollmentCode request) => Report(MintEnrollmentCode(request));
    [On] public Task OnRevokeEnrolledDevice(SettingsRevokeEnrolledDevice request) => Report(RevokeEnrolledDevice(request));
    [On] public Task OnConfirmPendingEnrollment(SettingsConfirmPendingEnrollment _) => Report(ConfirmPendingEnrollment());
    [On] public Task OnCancelPendingEnrollment(SettingsCancelPendingEnrollment _) => Report(CancelPendingEnrollment());
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));

    // Settings hears every action's outcome: it shows the status, or the rejection banner and the Rejected an operation caller reads.
    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

    public async Task<SettingsActionResult> LaunchBrowserPairing(SettingsLaunchBrowserPairing request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var cloudBase = ResolveCloudLinkUrl(request.CloudUrl);
        if (!DeviceEnrollUri.TryParseServer(cloudBase, out var serverUri, out var error))
        {
            var msg = error ?? "Cloud URL is invalid.";
            await Show(State with { DevicePairingFeedback = msg, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(msg);
        }

        var target = DeviceEnrollUri.BuildBrowserLinkUrl(serverUri);
        if (OpenBrowserAction is not null)
        {
            try
            {
                OpenBrowserAction(target);
                await Show(State with
                {
                    CloudLinkUrl = cloudBase,
                    DevicePairingFeedback = $"Opened {target.AbsoluteUri} in your browser. Complete sign-in to pair this PC.",
                    DevicePairingFeedbackIsError = false,
                });
                return new SettingsActionResult("Opened browser pairing flow.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning(ex, "Could not launch browser for cloud pairing at {Url}.", target.AbsoluteUri);
            }
        }

        var copyable = $"Open {target.AbsoluteUri} in your browser to sign in and pair this PC.";
        await Show(State with { CloudLinkUrl = cloudBase, DevicePairingFeedback = copyable, DevicePairingFeedbackIsError = false });
        return new SettingsActionResult("Ready to pair in browser.");
    }

    public async Task<SettingsActionResult> ToggleManualPairing()
    {
        await Show(State.ToggleManualPairing());
        return new SettingsActionResult("Toggled manual pairing.");
    }

    public async Task<SettingsActionResult> PairDevice(SettingsPairDevice request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var rawServer = string.IsNullOrWhiteSpace(request.Server) ? ResolveCloudLinkUrl() : request.Server;
        if (!DeviceEnrollUri.TryParseServer(rawServer, out var serverUri, out var serverError))
        {
            var msg = serverError ?? "Invalid server URL.";
            await Show(State with { DevicePairingFeedback = msg, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(msg);
        }

        if (!DeviceEnrollUri.ValidateCode(request.Code, out var parsedCode, out var codeError))
        {
            var msg = codeError ?? "Invalid pairing code.";
            await Show(State with { DevicePairingFeedback = msg, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(msg);
        }

        if (DeviceLink is not { } link)
        {
            await Show(State with { DevicePairingFeedback = "Device link service is unavailable in this host.", DevicePairingFeedbackIsError = true });
            return new SettingsActionResult("Device link service is unavailable.");
        }

        try
        {
            var status = await link.Join(serverUri!, parsedCode);
            await Show(State.ApplyLinkStatus(status) with
            {
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri!.Host}.",
                DevicePairingFeedbackIsError = false,
            });
            return new SettingsActionResult($"Connected this PC to {serverUri.Host}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Device pairing failed in Settings.");
            await Show(State with { DevicePairingFeedback = ex.Message, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(ex.Message);
        }
    }

    public async Task<SettingsActionResult> ConfirmPendingEnrollment()
    {
        if (PendingEnrollmentStore is null || !PendingEnrollmentStore.TryConsume(out var serverUri, out var parsedCode) || serverUri is null)
        {
            const string msg = "No pending link request to confirm.";
            await Show(State with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = msg, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(msg);
        }

        if (DeviceLink is not { } link)
        {
            const string msg = "Device link service is unavailable in this host.";
            await Show(State with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = msg, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult("Device link service is unavailable.");
        }

        try
        {
            var status = await link.Join(serverUri, parsedCode);
            await Show(State.ApplyLinkStatus(status) with
            {
                PendingEnrollmentServerOrigin = null,
                PendingEnrollmentExpiresAt = null,
                ShowManualPairingForm = false,
                DevicePairingFeedback = $"Linked to {serverUri.GetLeftPart(UriPartial.Authority)}.",
                DevicePairingFeedbackIsError = false,
            });
            return new SettingsActionResult($"Connected this PC to {serverUri.Host}.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Confirming pending device enrollment failed in Settings.");
            await Show(State with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = ex.Message, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(ex.Message);
        }
    }

    public async Task<SettingsActionResult> CancelPendingEnrollment()
    {
        PendingEnrollmentStore?.Clear();
        const string msg = "Cancelled pending link request.";
        await Show(State with { PendingEnrollmentServerOrigin = null, PendingEnrollmentExpiresAt = null, DevicePairingFeedback = msg, DevicePairingFeedbackIsError = false });
        return new SettingsActionResult(msg);
    }

    public async Task<SettingsActionResult> DisconnectDevice()
    {
        if (DeviceLink is not { } link)
        {
            await Show(State with { DevicePairingFeedback = "Device link service is unavailable in this host.", DevicePairingFeedbackIsError = true });
            return new SettingsActionResult("Device link service is unavailable.");
        }

        try
        {
            await link.Leave();
            var status = await link.Status();
            await Show(State.ApplyLinkStatus(status) with { DevicePairingFeedback = "Disconnected this PC from IntoChat Cloud.", DevicePairingFeedbackIsError = false });
            return new SettingsActionResult("Disconnected this PC.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or HttpRequestException or TaskCanceledException)
        {
            Log.LogWarning(ex, "Disconnecting device link failed in Settings.");
            await Show(State with { DevicePairingFeedback = ex.Message, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(ex.Message);
        }
    }

    public async Task<SettingsActionResult> MintEnrollmentCode(SettingsMintEnrollmentCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (DeviceEnrollment is not { } enrollment)
        {
            await Show(State with { DevicePairingFeedback = "Device enrollment is unavailable in this host.", DevicePairingFeedbackIsError = true });
            return new SettingsActionResult("Device enrollment is unavailable.");
        }

        try
        {
            var code = await enrollment.Mint();
            var expiresAt = Context.Time.GetUtcNow() + Code.Validity;
            var serverUrl = ResolveCloudLinkUrl(request.ServerUrl);
            var handoffUri = DeviceEnrollUri.Build(new Uri(serverUrl, UriKind.Absolute), code).OriginalString;
            var refreshed = await RefreshProjectionAsync(State);
            await Show(refreshed with
            {
                MintedEnrollmentCode = code.Value,
                MintedEnrollmentExpiresAt = expiresAt,
                MintedEnrollmentHandoffUri = handoffUri,
                DevicePairingFeedback = "Generated a single-use pairing code.",
                DevicePairingFeedbackIsError = false,
            });
            return new SettingsActionResult("Generated device pairing code.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await Show(State with { DevicePairingFeedback = ex.Message, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(ex.Message);
        }
    }

    public async Task<SettingsActionResult> RevokeEnrolledDevice(SettingsRevokeEnrolledDevice request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.MachineId))
        {
            return new SettingsActionResult("No machine id specified.");
        }

        if (DeviceEnrollment is not { } enrollment)
        {
            await Show(State with { DevicePairingFeedback = "Device enrollment is unavailable in this host.", DevicePairingFeedbackIsError = true });
            return new SettingsActionResult("Device enrollment is unavailable.");
        }

        try
        {
            var machineId = request.MachineId.Trim();
            await enrollment.Revoke(machineId);
            if (ConnectedComputeRouter is not null && TryBrainOrNull() is { Value.Length: > 0 } brain)
            {
                await ConnectedComputeRouter.MarkOfflineAsync(brain, machineId);
            }

            var refreshed = await RefreshProjectionAsync(State);
            var msg = $"Revoked device '{machineId}'.";
            await Show(refreshed with { DevicePairingFeedback = msg, DevicePairingFeedbackIsError = false });
            return new SettingsActionResult(msg);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            await Show(State with { DevicePairingFeedback = ex.Message, DevicePairingFeedbackIsError = true });
            return new SettingsActionResult(ex.Message);
        }
    }

    // What this PC lends the brain, as the owner's own press (the switch's command to this screen, so their call): the device link
    // decides first, and only a change it accepted is kept here and in the variable. A refusal is Settings' rejection banner, and the
    // switch draws the value it had.
    private async Task<SettingsActionResult> SetDeviceConsent(SettingsSetDeviceConsent request)
    {
        ArgumentNullException.ThrowIfNull(request);
        bool? current = request.Key switch
        {
            SettingsControls.AllowClientCodeSandbox => State.AllowClientCodeSandbox,
            SettingsControls.AllowWindowsFolderGateway => State.AllowWindowsFolderGateway,
            SettingsControls.AllowConsole => State.AllowConsole,
            SettingsControls.AllowConnectedEngineering => State.AllowConnectedEngineering,
            SettingsControls.AllowLanMobile => State.AllowLanMobile,
            _ => null,
        };
        if (current is null || current == request.IsOn || SettingsRules.IsManaged(State.Variables, request.Key)) { return new SettingsActionResult("Devices"); }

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
            if (await TryCallDeviceLinkAsync(change) is { } refused) { return SettingsActionResult.Refused(refused); }
        }

        try { await UserSettings.SetVariable($"settings.toggle.{request.Key}", on ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping device consent persistence."); }

        var next = request.Key switch
        {
            SettingsControls.AllowClientCodeSandbox => State with { AllowClientCodeSandbox = on },
            SettingsControls.AllowWindowsFolderGateway => State with { AllowWindowsFolderGateway = on },
            SettingsControls.AllowConsole => State with { AllowConsole = on },
            SettingsControls.AllowLanMobile => State with { AllowLanMobile = on },
            _ => State with { AllowConnectedEngineering = on },
        };
        switch (request.Key)
        {
            case SettingsControls.AllowClientCodeSandbox: ClientComputeConsent?.Set(on); break;
            case SettingsControls.AllowWindowsFolderGateway: ClientResourceConsent?.SetAllowWindowsFolderGateway(on); break;
            case SettingsControls.AllowConsole: ClientResourceConsent?.SetAllowConsole(on); break;
            case SettingsControls.AllowLanMobile:
                try
                {
                    var home = Configuration?[IntoChatOSNames.HomeKey]
                        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
                    IntoChat.OS.Contracts.DesktopNetworkSettings.Write(
                        Path.Combine(home, "run"),
                        new IntoChat.OS.Contracts.DesktopNetworkSettings(AllowLanMobile: on));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.LogDebug(ex, "Skipping desktop network settings persistence.");
                }
                break;
            default: ClientEngineeringConsent?.SetAllowConnectedEngineering(on); break;
        }
        await Show(next);
        return new SettingsActionResult("Devices");
    }

    private static string? Value(IReadOnlyDictionary<string, string>? values, string field)
        => values is not null && values.TryGetValue(field, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override Node Render(DevicesSettingsState state)
        => SettingsGeneralAndDevicesView.RenderDevicesSection(state, ChildBuilders);

    private async Task<DevicesSettingsState> RefreshProjectionAsync(DevicesSettingsState current)
    {
        var isCloud = ResolveIsCloudTopology();
        var cloudUrl = ResolveCloudLinkUrl();
        var pending = !isCloud ? PendingEnrollmentStore?.Current : null;
        IReadOnlyList<UserVariableEntry> vars = current.Variables ?? [];
        try
        {
            var user = await UserSettings.Read();
            if (user.Variables is not null) { vars = user.Variables; }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional in minimal host."); }

        var next = current with
        {
            IsCloudTopology = isCloud,
            CloudLinkUrl = cloudUrl,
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
                var liveNodes = ConnectedComputeRouter is not null && TryBrainOrNull() is { Value.Length: > 0 } brain
                    ? await ConnectedComputeRouter.ListNodesAsync(brain)
                    : [];
                var byMachine = liveNodes.ToDictionary(static n => n.MachineId, StringComparer.Ordinal);
                next = next with
                {
                    EnrolledDevices = enrolled.Select(d =>
                    {
                        byMachine.TryGetValue(d.MachineId, out var live);
                        return new SettingsEnrolledDeviceRow(
                            d.MachineId,
                            string.IsNullOrWhiteSpace(d.Name) ? d.MachineId : d.Name,
                            !d.Revoked && live is { Status: ComputeNodeStatus.Online },
                            d.Revoked,
                            d.EnrolledAt,
                            live?.LastHeartbeatAt,
                            live?.AdvertisedCapabilities ?? [],
                            live?.ConsentedFolderLabels ?? []);
                    }).ToArray(),
                };
            }
            // A refresh inside a reaction is not the owner present, so the list is refused: the rows last read stay (Refresh devices reads
            // them again as the owner's own press).
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceEnrollment.List."); }
        }

        return next;
    }

    // The device link's refusal, or null when it took the change or this host has no link to ask (a minimal host). A refusal is the
    // person's to see (Settings' rejection banner) and is logged as a warning, never only at Debug.
    private async Task<Rejected?> TryCallDeviceLinkAsync(Func<IDeviceLink, Task> action)
    {
        if (DeviceLink is not { } link) { return null; }
        try
        {
            await action(link);
            return null;
        }
        catch (UnauthorizedAccessException refused)
        {
            Log.LogWarning(refused, "The device link refused a change from Settings.");
            return ConsentRefusal;
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDeviceLink call in minimal host."); return null; }
    }

    internal const string ConsentRefused = "Only the brain's owner, signed in on this PC, can change what this PC lends the brain.";

    // The rejection a refused consent change is: Settings draws it as its warning banner above the section.
    internal static Rejected ConsentRefusal => new("settings.set-device-consent", ["device-link.owner-only"], [ConsentRefused]);

    private bool ResolveIsCloudTopology()
    {
        var raw = Configuration?[IntoChatOSNames.TopologyKey];
        return string.IsNullOrWhiteSpace(raw)
            ? State.IsCloudTopology
            : string.Equals(IntoChatOSNames.CanonicalTopology(raw), IntoChatOSNames.TopologyCloud, StringComparison.Ordinal);
    }

    private string ResolveCloudLinkUrl(string? overrideUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(overrideUrl) && DeviceEnrollUri.TryParseServer(overrideUrl, out var parsedOverride, out _))
        {
            return parsedOverride!.AbsoluteUri.TrimEnd('/');
        }

        var configured = Configuration?["IntoChatOS:CloudUrl"] ?? Configuration?["IntoChatOS:PublicUrl"] ?? State.CloudLinkUrl;
        return DeviceEnrollUri.TryParseServer(configured, out var parsedConfig, out _)
            ? parsedConfig!.AbsoluteUri.TrimEnd('/')
            : DeviceEnrollUri.DefaultCloudUrl;
    }

    private BrainId? TryBrainOrNull()
        => ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in DevicesSettings."));
}
