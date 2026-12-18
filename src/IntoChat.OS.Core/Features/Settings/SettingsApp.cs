/*
# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, app-setting, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Declarative System Settings shell for IntoChat OS.
Owns navigation (`SettingsAppState`) and hands each page to one bounded section that renders it through
the single page renderer. Every page state is hydrated lazily when its section is active.
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Web;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Apps.Settings;

[Neuron("app.settings")]
[OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed class SettingsApp : AggregateScreen<SettingsAppState>, IScreen, INavigatedTo<SettingsNavArgs>, INavigatedFrom
{
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;
    public const string AppName = ShippedApps.Settings;
    public const string TogglePrefix = "app-toggle-";
    internal const string ConsentRefused = DevicesSettingsDomain.ConsentRefused;

    private AppearanceDomain Appearance { get; }
    private DevicesSettingsDomain Devices { get; }
    private ConnectionsSettingsDomain Connections { get; }
    private ModelsSettingsDomain Models { get; }
    private WorkspaceSettingsDomain Workspace { get; }
    private AppsSettingsDomain Apps { get; }
    private DangerDomain Danger { get; } = new();
    private PinVaultStatusReader? PinVaultReader { get; }
    private PinVaultProvisioner? PinVaultProvisioner { get; }
    private PinnedSecretReceiverVault? PinVaultReceiver { get; }
    private ILogger Log { get; }

    public SettingsApp() : this(preferenceStore: null) { }

    [ActivatorUtilitiesConstructor]
    public SettingsApp(
        BrainPreferenceStore? preferenceStore = null,
        IConfiguration? configuration = null,
        IPendingDeviceEnrollmentStore? pendingStore = null,
        IConnectedComputeRouter? computeRouter = null,
        IClientCodeSandboxConsent? codeSandboxConsent = null,
        IClientResourceConsent? resourceConsent = null,
        IClientEngineeringConsent? engineeringConsent = null,
        Action<Uri>? openBrowser = null,
        TunnelSwitch? tunnel = null,
        IBrainOwners? brainOwners = null,
        IConnectionCommands? connectionCommands = null,
        IOAuthDeviceFlow? deviceFlow = null,
        IConnectionSecretBinder? secretBinder = null,
        IReadOnlyList<ConnectorDefinition>? connectorDefinitions = null,
        MachineId? machineId = null,
        IBrainProviderKeyStatus? providerKeyStatus = null,
        ISecretVaultPort? secretVaultPort = null,
        IEnumerable<ICredentialVault>? credentialVaults = null,
        IOptions<WebModuleOptions>? webOptions = null,
        ILogger<SettingsApp>? logger = null,
        PinVaultStatusReader? pinVaultStatusReader = null,
        PinVaultProvisioner? pinVaultProvisioner = null,
        IntoChat.Mesh.Domain.DynamicMeshTrustStore? meshTrustStore = null,
        IntoChat.Mesh.Domain.UserspaceWireGuardTunnelSupervisor? tunnelSupervisor = null,
        IntoChat.Mesh.Domain.StunHolePuncher? stunPuncher = null)
    {
        var vaultArray = credentialVaults?.ToArray() ?? [];
        Appearance = new AppearanceDomain(preferenceStore);
        Devices = new DevicesSettingsDomain(configuration, pendingStore, computeRouter, codeSandboxConsent, resourceConsent, engineeringConsent, openBrowser, meshTrustStore, tunnelSupervisor, stunPuncher);
        Connections = new ConnectionsSettingsDomain(tunnel, brainOwners, connectionCommands, deviceFlow, secretBinder, connectorDefinitions);
        Models = new ModelsSettingsDomain(machineId, providerKeyStatus, secretVaultPort, vaultArray, webOptions, configuration, secretBinder);
        Workspace = new WorkspaceSettingsDomain();
        Apps = new AppsSettingsDomain();
        PinVaultReceiver = vaultArray.OfType<PinnedSecretReceiverVault>().FirstOrDefault();
        PinVaultReader = pinVaultStatusReader ?? (PinVaultReceiver is not null ? new PinVaultStatusReader(PinVaultReceiver, configuration) : null);
        PinVaultProvisioner = pinVaultProvisioner ?? (PinVaultReader is not null ? new PinVaultProvisioner(configuration, statusReader: PinVaultReader) : null);
        Log = (ILogger?)logger ?? NullLogger<SettingsApp>.Instance;
    }

    public static IReadOnlyList<string> Pillars { get; } =
    [
        "General & Appearance",
        "AI & Connections",
        "System & Advanced",
    ];

    public static IReadOnlySet<string> AdvancedSectionIds { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "keys", "vault", "variables", "danger" };

    public static bool IsAdvancedSection(string? sectionId) =>
        !string.IsNullOrWhiteSpace(sectionId) && AdvancedSectionIds.Contains(sectionId);

    public static IReadOnlyList<SettingsSearchEntry> SearchIndex { get; } =
    [
        new("general", "General", "profile display name appearance density compact comfortable spacious theme dark light auto language timezone date format", "os://window/settings?section=general", "sliders-horizontal", "General & Appearance"),
        new("desktop", "Desktop & Dock", "dock pinned apps bar widgets notifications clock background tone cream sand peat ink style preset density radius motion accent", "os://window/settings?section=desktop", "monitor", "General & Appearance"),
        new("notifications", "Notifications", "alerts approvals finished tasks mentions quiet hours schedule", "os://window/settings?section=notifications", "bell", "General & Appearance"),
        new("keyboard", "Keyboard", "shortcuts hotkeys desktop conversation editor command palette", "os://window/settings?section=keyboard", "keyboard", "General & Appearance"),
        new("files", "Files", "storage drive local computer folder desktop mode synced folders conflict naming", "os://sheet/conflict", "folder", "General & Appearance"),
        new("models", "AI Models", "ai models roles chat think fast hear speak talk embed image providers ollama foundry lm studio claude gpt gemini openai anthropic google xai openrouter local inference reasoning effort voice persona default model web search brave tavily tool servers connected devices code sandbox", "os://window/settings?section=models", "sparkles", "AI & Connections"),
        new("connections", "Connections", "postgres salesforce google drive github slack integrations webhook oauth reconnect devices pc", "os://window/settings?section=connections", "plug", "AI & Connections"),
        new("apps", "Apps", "installed apps store link install permissions capabilities memory assistant", "os://sheet/install", "layout-grid", "AI & Connections"),
        new("team", "People & Team", "teammates roster owner member guest invite person permissions circles friends codes", "os://window/settings?section=team", "users", "AI & Connections"),
        new("billing", "Billing", "usage consumption credits balance auto top-up monthly spend limit payment invoices compute", "os://window/settings?section=billing", "credit-card", "AI & Connections"),
        new("keys", "API Keys", "personal api key secrets token encryption vault 1password vaultwarden anthropic openai openrouter xai grok groq mistral google brave tavily", "os://window/secure", "key-round", "System & Advanced"),
        new("vault", "Credentials & Vault", "vault secrets password manager 1password vaultwarden bitwarden credential store connect", "os://window/settings?section=vault", "key-round", "System & Advanced"),
        new("variables", "Environment & Secrets", "environment variables key value table sealed secret vault scope local workspace system", "os://window/settings?section=variables", "braces", "System & Advanced"),
        new("danger", "Reset & Archive", "export archive zip delete account reset workspace pause assistant resume assistant", "os://window/settings?section=danger", "triangle-alert", "System & Advanced"),
    ];

    public static AppBundle Bundle => AppBundle.FromScreen<SettingsApp>(
        "settings",
        "2.1.0",
        description: "Your preferences, AI models, connections, and workspace controls.",
        operations:
        [
            new("open", "Show Settings on the section requested (General when empty or unknown)."),
            new("read", "Publish the current preferences to {app}/preferences."),
            new("refresh-connections", "Refresh your connected accounts and available integrations."),
            new("save-preferences", "Save display name and appearance preferences, checking for unsaved conflicts."),
            new("reload-preferences", "Discard unsaved edits and reload your stored preferences."),
            new("reconcile-preferences", "Refresh unchanged fields from stored preferences while keeping unsaved edits."),
            new("navigate", "Open the settings section (and sub-page) named by Input."),
            new("go-back", "Return to the previous settings page."),
            new("export-brain", "Export a portable backup archive of your workspace settings and profile."),
            new("import-brain", "Restore a portable backup archive into your workspace settings and profile."),
            new("set-variable", "Save or update a workspace configuration variable."),
            new("set-budget", "Update your 30-day monthly compute spend cap."),
            new("connection-probe", "Check the health of a connected integration."),
            new("connection-disconnect", "Disconnect a connected integration from your workspace."),
            new("device-flow-start", "Start a browser sign-in flow for a connected service."),
            new("device-flow-complete", "Complete a pending browser sign-in flow."),
            new("mcp-add", "Connect an external tool server to your workspace."),
            new("mcp-remove", "Disconnect an external tool server from your workspace."),
            new("app-setting", "Change a setting on an app's page under Settings > Apps."),
        ]);

    public static string NormalizeSection(string? section) => SettingsAppState.NormalizeSection(section);
    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query) => SettingsAppState.FilterSections(query);
    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);

    protected override string Title => State.Title;
    public new SettingsAppState State => base.State;
    public new Rejected? LastRejection => State.LastRejection ?? base.LastRejection;
    public View Render() => PreviewView(State);

    private SettingsHost Sections { get; } = SettingsHost.Default;
    private SettingsTurn Turn => new(Context, Brain, ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in SettingsApp.")), Log);
    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>,
        Child<ICheckBoxControl, CheckBoxProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ThemeMode);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.Language);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.TimeZoneChoice);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.DateFormatChoice);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.StylePreset);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.BarLayout);
        await FollowChild<ICheckBoxControl, Toggled>(DangerSection.CancelInoFlowsKey);
        await RegisterChildForms();

        foreach (var role in Enum.GetValues<ModelRole>()) { await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.RoleKey(role)); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.AiStackPreset);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.WebSearchProvider);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ReasoningEffort);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.VoicePersona);
        if (Models.MachineId is { Value.Length: > 0 } machine) { await FollowOptionalAsync<IDevice, InstallChanged>($"devices/{machine.Value}", Log); }

        foreach (var key in SettingsControls.NotificationToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.MemoryScope);
    }

    private async Task RegisterChildForms()
    {
        foreach (var formKey in SettingsControls.SubmittedFormKeys)
        {
            await FollowChild<IFormControl, Submitted>(formKey);
        }

        foreach (var provider in ProviderCredentialCatalog.All)
        {
            await FollowChild<IFormControl, Submitted>(SettingsControls.ProviderKeyFormKey(provider.Id));
        }
    }

    async Task<DigitalBrain.Units.PublishedView?> IScreen.ReadChild(string path)
    {
        try
        {
            return await base.ReadChild(path);
        }
        catch (DigitalBrain.Units.ActivationRefusedException refused) when (refused.Reason == DigitalBrain.Units.ActivationRefusedException.UnknownChild)
        {
            var trimmed = path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
            if (!trimmed.Contains('/', StringComparison.Ordinal)
                && SettingsControls.IsKnownFormChildKey(trimmed)
                && IsAttached
                && Context.ClassOf("control.form") is not null)
            {
                var childId = new NeuronId(Id.Brain, "control.form", ScreenExtensions.ChildAddress(Id, trimmed));
                return await Get<IScreen>(childId).Read();
            }

            throw;
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<SettingsNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);
        await UpdateAsync(await SyncActiveSectionAsync(State.ApplyArrival(arrival.Args, ActiveTransition)));
    }

    public Rule CanNavigateFrom(NavigationDeparture departure) { ArgumentNullException.ThrowIfNull(departure); return State.CanDepart(departure.Force); }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return departure.Force && State.HasUnsavedChanges ? UpdateAsync(State with { HasUnsavedChanges = false }) : Task.CompletedTask;
    }

    [On]
    public async Task Open(SettingsOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (requested, subPage) = SplitSectionPath(request.Section);
        var section = string.IsNullOrWhiteSpace(requested) ? State.Section : NormalizeSection(requested);
        var next = State with { Section = section, SubPage = subPage, Sheet = null, Title = "Settings", Status = "Settings" };
        await UpdateAsync(await SyncActiveSectionAsync(next, resolveAutomaticModel: true));
    }

    [On] public async Task Read(SettingsRead request) { ArgumentNullException.ThrowIfNull(request); await UpdateAsync(await SyncActiveSectionAsync(State)); }
    [On] public async Task Navigate(SettingsNavigate request) { ArgumentNullException.ThrowIfNull(request); await UpdateAsync(await SyncActiveSectionAsync(State.Navigate(request.Section, request.SubPage, request.Sheet, request.SearchQuery))); }
    [On] public async Task GoBack(SettingsGoBack request) { ArgumentNullException.ThrowIfNull(request); await UpdateAsync(await SyncActiveSectionAsync(State.GoBack())); }
    [On] public Task ClearSearch(SettingsClearSearch request) { ArgumentNullException.ThrowIfNull(request); return UpdateAsync(State.Filter("")); }
    [On] public Task Filter(SettingsFilter filter) { ArgumentNullException.ThrowIfNull(filter); return UpdateAsync(State.Filter(filter.Value?.Trim() ?? "")); }
    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });

    [On] public Task ReloadPreferences(SettingsReloadPreferences _) => RunAsync(Appearance.ReloadPreferencesAsync(Turn, State));
    [On] public Task SavePreferences(SettingsSavePreferences request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Appearance.SavePreferencesAsync(Turn, State, request)); }
    [On] public Task ExportBrain(SettingsExportBrain _) => RunAsync(Danger.ExportBrainAsync(Turn, State));
    [On] public Task ImportBrain(SettingsImportBrain request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Danger.ImportBrainAsync(Turn, State, request)); }
    [On] public Task StopIno(SettingsStopIno request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Danger.StopInoAsync(Turn, State, request)); }
    [On] public Task DismissStopIno(SettingsDismissStopIno _) => UpdateAsync(State with { General = State.General with { ConfirmingInoStop = false } });
    [On] public Task ResumeIno(SettingsResumeIno _) => RunAsync(Danger.ResumeInoAsync(Turn, State));

    [On] public Task RefreshDevices(SettingsRefreshDevices _) => RunAsync(Devices.RefreshAsync(Turn, State));
    [On] public Task SubmitPairing(SettingsSubmitPairing request) { ArgumentNullException.ThrowIfNull(request); return PairDevice(new SettingsPairDevice(DevicesSettingsDomain.FormField(request.Values, "server"), DevicesSettingsDomain.FormField(request.Values, "code"))); }
    [On] public Task LaunchBrowserPairing(SettingsLaunchBrowserPairing request) { ArgumentNullException.ThrowIfNull(request); var (next, outcome) = Devices.LaunchBrowserPairing(Turn, State, request); return ApplyOutcomeAsync(next, outcome); }
    [On] public Task ToggleManualPairing(SettingsToggleManualPairing _) => ApplyOutcomeAsync(State with { Devices = State.Devices.ToggleManualPairing() }, new SettingsActionResult("Toggled manual pairing."));
    [On] public Task PairDevice(SettingsPairDevice request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.PairDeviceAsync(Turn, State, request)); }
    [On] public Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment _) => RunAsync(Devices.ConfirmPendingEnrollmentAsync(Turn, State));
    [On] public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment _) { var (next, outcome) = Devices.CancelPendingEnrollment(State); return ApplyOutcomeAsync(next, outcome); }
    [On] public Task DisconnectDevice(SettingsDisconnectDevice _) => RunAsync(Devices.DisconnectDeviceAsync(Turn, State));
    [On] public Task MintEnrollmentCode(SettingsMintEnrollmentCode request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.MintEnrollmentCodeAsync(Turn, State, request)); }
    [On] public Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.RevokeEnrolledDeviceAsync(Turn, State, request)); }
    [On] public Task SetDeviceConsent(SettingsSetDeviceConsent request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.SetDeviceConsentAsync(Turn, State, request)); }
    [On] public Task UpdateGpuSharePolicy(SettingsUpdateGpuSharePolicy request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.UpdateGpuSharePolicyAsync(Turn, State, request)); }
    [On] public Task StartNvidiaPairPin(SettingsStartNvidiaPairPin request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.StartNvidiaPairPinAsync(Turn, State, request)); }
    [On] public Task CompleteNvidiaPairPin(SettingsCompleteNvidiaPairPin request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.CompleteNvidiaPairPinAsync(Turn, State, request)); }
    [On] public Task RemoveNvidiaPairNode(SettingsRemoveNvidiaPairNode request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.RemoveNvidiaPairNodeAsync(Turn, State, request)); }
    [On] public Task RevokeMeshPeer(SettingsRevokeMeshPeer request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.RevokeMeshPeerAsync(Turn, State, request)); }
    [On] public Task CheckSystemUpdate(SettingsCheckSystemUpdate _) => RunAsync(Devices.CheckSystemUpdateAsync(Turn, State));
    [On] public Task StageSystemUpdate(SettingsStageSystemUpdate _) => RunAsync(Devices.StageSystemUpdateAsync(Turn, State));
    [On] public Task RebootIntoUpdate(SettingsRebootIntoUpdate _) => RunAsync(Devices.RebootIntoUpdateAsync(Turn, State));
    [On] public Task RunSiliconSelfTest(SettingsRunSiliconSelfTest _) => RunAsync(Devices.RunSiliconSelfTestAsync(Turn, State));
    [On] public Task GenerateSovereignMeshInvite(SettingsGenerateSovereignMeshInvite request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.GenerateSovereignMeshInviteAsync(Turn, State, request)); }
    [On] public Task AcceptSovereignMeshInvite(SettingsAcceptSovereignMeshInvite request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.AcceptSovereignMeshInviteAsync(Turn, State, request)); }
    [On] public Task ConfigureIntoChatCloudMode(SettingsConfigureIntoChatCloudMode request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.ConfigureIntoChatCloudModeAsync(Turn, State, request)); }
    [On] public Task SyncIntoChatCloud(SettingsSyncIntoChatCloud request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Devices.SyncIntoChatCloudAsync(Turn, State, request)); }

    [On]
    public async Task UnlockPinVaultGui(SettingsUnlockPinVaultGui request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (PinVaultProvisioner is null)
        {
            await UpdateAsync(State with { Status = "Credential vault is not configured on this device." });
            return;
        }

        var result = await PinVaultProvisioner.UnlockWithGuiAsync(request.EntryName);
        var refreshed = await SyncActiveSectionAsync(State);
        await UpdateAsync(refreshed with { Status = result.Summary });
    }

    [On]
    public async Task MigratePinVaultLegacy(SettingsMigratePinVaultLegacy request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (PinVaultProvisioner is null)
        {
            await UpdateAsync(State with { Status = "Credential vault is not configured on this device." });
            return;
        }

        var result = await PinVaultProvisioner.MigrateLegacyEntriesAsync(request.EntryName);
        var refreshed = await SyncActiveSectionAsync(State);
        await UpdateAsync(refreshed with { Status = result.Summary });
    }

    [On] public Task RefreshConnections(SettingsRefreshConnections request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.RefreshConnectionsAsync(Turn, State, request)); }
    [On] public Task StartDeviceFlow(SettingsStartDeviceFlow request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.StartDeviceFlowAsync(Turn, State, request)); }
    [On] public Task CompleteDeviceFlow(SettingsCompleteDeviceFlow request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.CompleteDeviceFlowAsync(Turn, State, request)); }
    [On] public Task ProbeConnection(SettingsProbeConnection request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.ProbeConnectionAsync(Turn, State, request)); }
    [On] public Task DisconnectConnection(SettingsDisconnectConnection request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.DisconnectConnectionAsync(Turn, State, request)); }
    [On] public Task McpAdd(SettingsMcpAdd request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.McpAddAsync(Turn, State, request)); }
    [On] public Task McpRemove(SettingsMcpRemove request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Connections.McpRemoveAsync(Turn, State, request)); }

    [On]
    public async Task OnSetConflictPolicy(SettingsSetConflictPolicy request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var policy = (request.Policy ?? "").Trim().ToLowerInvariant();
        if (policy is not ("fail" or "rename" or "overwrite"))
        {
            await RejectAsync(new Rejected("set-conflict-policy", ["invalid_conflict_policy"], ["Conflict policy must be 'fail', 'rename', or 'overwrite'."]));
            return;
        }
        await Turn.UserSettings.SetVariable("files.conflict-policy", policy);
        await UpdateAsync(State with { Sheet = null, Status = $"Saved file conflict policy: {policy}." });
    }

    [On] public Task SetBudget(SettingsSetBudget request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Models.SetBudgetAsync(Turn, State, request)); }
    [On] public async Task OnInstallChanged(InstallChanged? changed) { if (changed is not null) { await Show(await Models.HandleInstallChangedAsync(Turn, State)); } }

    [On] public Task SetVariable(SettingsSetVariable request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Workspace.SetVariableAsync(Turn, State, request)); }
    [On] public async Task MintFriendCode(SettingsMintFriendCode _) => await UpdateAsync(await Workspace.MintFriendCodeAsync(Turn, State));
    [On] public async Task RedeemFriendCode(SettingsRedeemFriendCode request) { ArgumentNullException.ThrowIfNull(request); var (next, rej) = await Workspace.RedeemFriendCodeAsync(Turn, State, request); if (rej is not null) { await RejectAsync(next, rej); } else { await UpdateAsync(next); } }
    [On] public async Task Unfriend(SettingsUnfriend request) { ArgumentNullException.ThrowIfNull(request); var (next, rej) = await Workspace.UnfriendAsync(Turn, State, request); if (rej is not null) { await RejectAsync(next, rej); } else { await UpdateAsync(next); } }
    [On] public Task LookupHandle(SettingsLookupHandle request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Workspace.LookupHandleAsync(Turn, State, request)); }
    [On] public Task SetFriendPermission(SettingsSetFriendPermission request) { ArgumentNullException.ThrowIfNull(request); return RunAsync(Workspace.SetFriendPermissionAsync(Turn, State, request)); }

    [On]
    public async Task ApplyAppSetting(SettingsAppSettingApply apply)
    {
        ArgumentNullException.ThrowIfNull(apply);
        if (await Apps.ApplyAppSettingAsync(Turn, State, apply.App, new AppSettingChange(apply.RowId, apply.On)) is { } next) { await UpdateAsync(next); }
    }

    [On] public Task AppFilter(SettingsAppFilter filter) { ArgumentNullException.ThrowIfNull(filter); return Show(State with { Apps = State.Apps with { ToolQuery = filter.Value?.Trim() ?? "" } }); }
    [On] public Task AppToggleSchema(SettingsAppToggleSchema toggle) { ArgumentNullException.ThrowIfNull(toggle); return Show(State with { Apps = State.Apps.ToggleOpenSchema(toggle.RowId) }); }
    [On] public async Task MemorySearch(SettingsMemorySearch search) { ArgumentNullException.ThrowIfNull(search); await Show(await Apps.MemorySearchAsync(Turn, State, search.Value)); }
    [On] public Task MemorySetScope(SettingsMemorySetScope scope) { ArgumentNullException.ThrowIfNull(scope); return Show(State with { Apps = State.Apps.SetMemoryScope(scope.Scope) }); }
    [On] public Task MemoryBeginEdit(SettingsMemoryBeginEdit edit) { ArgumentNullException.ThrowIfNull(edit); return Show(State with { Apps = State.Apps.ToggleMemoryEdit(edit.ItemId) }); }
    [On] public Task MemoryCancelEdit(SettingsMemoryCancelEdit _) => Show(State with { Apps = State.Apps with { MemoryEditingId = null, Error = null } });
    [On] public Task MemoryClearExport(SettingsMemoryClearExport _) => Show(State with { Apps = State.Apps with { MemoryExportJson = null } });
    [On] public Task MemoryClearInput(SettingsMemoryClearInput input) { ArgumentNullException.ThrowIfNull(input); return Show(State with { Apps = State.Apps with { MemoryClearConfirmation = input.Value ?? "" } }); }
    [On] public Task MemorySaveRule(SettingsMemorySaveRule req) { ArgumentNullException.ThrowIfNull(req); return RunAsync(Apps.MemorySaveRuleAsync(Turn, State, req)); }
    [On] public Task MemorySaveFact(SettingsMemorySaveFact req) { ArgumentNullException.ThrowIfNull(req); return RunAsync(Apps.MemorySaveFactAsync(Turn, State, req)); }
    [On] public Task MemoryDelete(SettingsMemoryDelete req) { ArgumentNullException.ThrowIfNull(req); return RunAsync(Apps.MemoryDeleteAsync(Turn, State, req)); }
    [On] public Task MemoryUndoDelete(SettingsMemoryUndoDelete _) => RunAsync(Apps.MemoryUndoDeleteAsync(Turn, State));
    [On] public Task MemoryExport(SettingsMemoryExport _) => RunAsync(Apps.MemoryExportAsync(Turn, State));
    [On] public Task MemoryBulkClear(SettingsMemoryBulkClear req) { ArgumentNullException.ThrowIfNull(req); return RunAsync(Apps.MemoryBulkClearAsync(Turn, State, req)); }

    [On]
    public async Task OnSetAppearance(SettingsSetAppearance request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!await Appearance.ApplyAppearanceAsync(Turn, request)) { return; }
        await UpdateAsync((await SyncActiveSectionAsync(State)) with { Status = "Appearance updated." });
    }

    [On]
    public async Task OnSetToggle(SettingsSetToggle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        SettingsAppState? next = request.Key switch
        {
            SettingsControls.WebhooksTunnel => await Connections.HandleWebhooksTunnelToggledAsync(Turn, State, request.IsOn),
            _ when SettingsControls.DesktopToggleKeys.Contains(request.Key, StringComparer.Ordinal) => await Appearance.HandleToggledAsync(Turn, State, request.Key, request.IsOn),
            _ => null,
        };
        if (next is not null) { await Show(next); }
    }

    [On]
    public async Task OnInlineSave(SettingsInlineSave request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var val = request.Value?.Trim() ?? string.Empty;
        switch (request.Field)
        {
            case "display-name":
                await SavePreferences(new SettingsSavePreferences(DisplayName: val));
                return;
            case "searxng-url":
                var (searxNext, searxRej) = await Models.SetSearxngUrlAsync(Turn, State, val);
                if (searxRej is not null) { await RejectAsync(searxRej); }
                else if (searxNext is not null) { await Show(searxNext); }
                return;
            case "install-model":
                if (await Models.InstallModelAsync(Turn, State, string.IsNullOrWhiteSpace(val) ? null : val) is { } installed) { await Show(installed); }
                return;
            case "friend-handle":
                await LookupHandle(new SettingsLookupHandle(val));
                return;
            case "friend-redeem":
                await RedeemFriendCode(new SettingsRedeemFriendCode(val));
                return;
            case "ollama-endpoint":
                await OnSubmitSheet(new SettingsSubmitSheet("ollama-config", new Dictionary<string, string> { ["endpoint"] = val }));
                return;
            case "sovereign-mesh-invite":
                await AcceptSovereignMeshInvite(new SettingsAcceptSovereignMeshInvite(val));
                return;
        }
    }

    [On]
    public async Task OnSubmitForm(SettingsSubmitForm request)
    {
        ArgumentNullException.ThrowIfNull(request);
        string? ValOrNull(string f) => request.Values is not null && request.Values.TryGetValue(f, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        string Val(string f) => request.Values is not null && request.Values.TryGetValue(f, out var v) ? v?.Trim() ?? "" : "";
        int IntVal(string f, int fallback) => int.TryParse(Val(f), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, 1, 10) : fallback;

        switch (request.Form)
        {
            case SettingsControls.InstallModel:
                if (await Models.InstallModelAsync(Turn, State, ValOrNull("model")) is { } installed) { await Show(installed); }
                return;
            case SettingsControls.SearxngUrl:
                var (searxNext, searxRej) = await Models.SetSearxngUrlAsync(Turn, State, Val("url"));
                if (searxRej is not null) { await RejectAsync(searxRej); }
                else if (searxNext is not null) { await Show(searxNext); }
                return;
            case SettingsControls.FriendHandle:
                await LookupHandle(new SettingsLookupHandle(Val("handle")));
                return;
            case SettingsControls.FriendRedeem:
                await RedeemFriendCode(new SettingsRedeemFriendCode(Val("code")));
                return;
            case SettingsControls.MemoryAddRuleForm or SettingsControls.MemoryAddFactForm or SettingsControls.MemoryEditItemForm:
                if (await Apps.HandleMemorySubmittedAsync(Turn, State, request.Form, Val, IntVal) is { } memResult) { await ApplyOutcomeAsync(memResult.Next, memResult.Outcome); }
                return;
        }
    }

    [On]
    public async Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild ?? string.Empty;
        SettingsAppState? next = string.Equals(key, DangerSection.CancelInoFlowsKey, StringComparison.Ordinal)
            ? Danger.HandleToggled(State, key, toggled.IsOn)
            : SettingsControls.NotificationToggleKeys.Contains(key, StringComparer.Ordinal)
                ? await Workspace.HandleToggledAsync(Turn, State, key, toggled.IsOn)
                : null;
        if (next is not null) { await Show(next); }
    }

    [On]
    public async Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var key = SignalChild;
        if (key is SettingsControls.ThemeMode or SettingsControls.Language or SettingsControls.TimeZoneChoice or SettingsControls.DateFormatChoice or SettingsControls.StylePreset or SettingsControls.BarLayout)
        {
            if (AppearanceDomain.BuildSelectionSave(State.General, key, changed.Id) is { } save) { await SavePreferences(save); }
            return;
        }
        if (string.Equals(key, SettingsControls.MemoryScope, StringComparison.Ordinal))
        {
            await MemorySetScope(new SettingsMemorySetScope(changed.Id));
            return;
        }
        var (next, rej) = await Models.HandleSelectionChangedAsync(Turn, State, key, changed.Id);
        if (rej is not null) { await RejectAsync(rej); }
        else if (next is not null) { await Show(next); }
    }

    [On]
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        var form = SignalChild;
        if (form is SettingsControls.GitHubPat or SettingsControls.MunclyConnect or SettingsControls.McpAddForm) { await RunAsync(Connections.HandleSubmittedAsync(Turn, State, form, submitted)); }
        else if (form == SettingsControls.InferenceNodeAddForm) { await RunAsync(Models.ConnectInferenceNodeAsync(Turn, State, submitted)); }
        else if (form == SettingsControls.ApiKeys || SettingsControls.IsProviderKeyFormKey(form)) { await Show(await Models.SealApiKeysAsync(Turn, State, submitted.SecretRefs)); }
    }

    [On]
    public async Task OnSubmitSheet(SettingsSubmitSheet request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sheet = string.IsNullOrWhiteSpace(request.Sheet) ? (State.Sheet ?? "") : request.Sheet.Trim();
        string Val(string key) => request.Values is not null && request.Values.TryGetValue(key, out var v) ? v?.Trim() ?? "" : "";

        switch (sheet)
        {
            case "install-link":
                var link = Val("link");
                if (Decision.Check("install-link", SettingsRules.InstallLinkUrlRule(link)) is { } refusedLink) { await RejectAsync(refusedLink.Rejection); return; }
                await Turn.UserSettings.SetVariable("apps.last-install-link", link);
                await UpdateAsync(State with { Sheet = null, Status = $"Inspecting Smart App manifest from {link}." });
                return;
            case "ollama-config":
                var endpoint = Val("endpoint");
                if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                {
                    await RejectAsync(new Rejected("ollama-config", ["invalid_endpoint"], ["Local server endpoint must be an absolute http or https URL."]));
                    return;
                }
                if (Turn.BrainId is { Value.Length: > 0 } nodeBrain)
                {
                    try
                    {
                        await Turn.Brain.Get<IntoChat.OS.Modules.AI.Connections.IInferenceConnection>(
                                IntoChat.OS.Modules.AI.Connections.IInferenceConnection.NeuronIdOf(nodeBrain, "local-ollama"))
                            .ConfigureNode(new IntoChat.OS.Modules.AI.Connections.InferenceNodeConfig(
                                endpoint,
                                "Local Ollama / OpenAI Server",
                                IntoChat.OS.Modules.AI.Connections.InferenceNodeKind.LocalServer));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Log.LogDebug(ex, "ConfigureNode optional when TestOS does not register IInferenceConnection.");
                    }
                }
                if (SettingsControls.TryNormalizeReasoningEffort(Val("reasoningEffort")) is { } effort) { await Turn.UserSettings.SetVariable(SettingsControls.ReasoningEffortVariable, effort); }
                await UpdateAsync((await SyncActiveSectionAsync(State)) with { Sheet = null, Status = $"Saved local model endpoint {endpoint}." });
                return;
            case "invite":
                var handle = Val("handle");
                if (string.IsNullOrWhiteSpace(handle)) { await RejectAsync(new Rejected("invite-teammate", ["handle_required"], ["Enter a teammate @handle to invite."])); return; }
                if (!string.IsNullOrWhiteSpace(Val("role"))) { await Turn.UserSettings.SetVariable("team.last-invite-role", Val("role")); }
                var (teamState, _) = await Workspace.LookupHandleAsync(Turn, State, new SettingsLookupHandle(handle));
                await UpdateAsync(teamState with { Section = "team", Sheet = null, Status = $"Looked up {handle} for invite." });
                return;
            case "export-archive":
                if (string.IsNullOrWhiteSpace(Val("archiveJson")))
                {
                    var (exportedState, exportResult) = await Danger.ExportBrainAsync(Turn, State);
                    await UpdateAsync(exportedState with { Section = "danger", Sheet = null, Status = exportResult.Status });
                    return;
                }
                var (importedState, importResult) = await Danger.ImportBrainAsync(Turn, State, new SettingsImportBrain(Val("archiveJson")));
                if (importResult.Rejection is { } rejectedImport) { await RejectAsync(importedState, rejectedImport); return; }
                await UpdateAsync(importedState with { Section = "danger", Sheet = null, Status = importResult.Status });
                return;
            case "confirm-delete":
                if (Decision.Check("confirm-delete", SettingsRules.SheetResetConfirmationRule(Val("confirmation"))) is { } refusedReset) { await RejectAsync(refusedReset.Rejection); return; }
                var afterStop = State;
                try { (afterStop, _) = await Danger.StopInoAsync(Turn, State, new SettingsStopIno(CancelFlows: true, Confirmed: true)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Security posture stop optional during brain reset confirmation."); }
                await UpdateAsync(afterStop with { Sheet = null, Status = "Brain reset confirmed." });
                return;
            case "conflict":
                await OnSetConflictPolicy(new SettingsSetConflictPolicy(Val("policy")));
                return;
            default:
                if (!string.IsNullOrWhiteSpace(sheet) && !string.IsNullOrWhiteSpace(Val("value"))) { await Turn.UserSettings.SetVariable($"settings.sheet.{SettingsControls.SheetFormKey(sheet)}", Val("value")); }
                await UpdateAsync(State with { Sheet = null, Status = $"Applied {sheet} configuration." });
                return;
        }
    }

    protected override Node Render(SettingsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = SettingsAppState.NormalizeSection(state.Section);
        var pageId = SubScreenOf(normalized, state.SubPage) == "devices" ? "devices" : normalized;
        var activeSlice = Sections.Render(pageId, new SettingsContext(state, state.General, ChildBuilders))
            ?? SettingsPageRenderer.Render(
                new SettingsPageModel("unavailable", "Settings", "This page is unavailable.", []),
                new SettingsContext(state, state.General, ChildBuilders));

        if (string.Equals(pageId, VaultSection.SectionId, StringComparison.OrdinalIgnoreCase))
        {
            activeSlice = CredentialVaultProviders.AttachPinVaultStatusChips(activeSlice, state.PinVaultSnapshot);
        }

        return SettingsShell.Render(state, activeSlice, state.LastRejection ?? base.LastRejection, ChildBuilders);
    }

    internal static string SubScreenOf(string section, string? subPage) => SettingsAppState.NormalizeSection(section) switch
    {
        "general" when string.Equals(subPage, "devices", StringComparison.OrdinalIgnoreCase) => "devices",
        "general" or "desktop" or "danger" => "general",
        "connections" or "files" => "connections",
        "models" or "billing" or "keys" or VaultSection.SectionId => "models",
        "apps" => "apps",
        _ => "workspace",
    };

    internal static (string? Section, string? SubPage) SplitSectionPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return (raw, null); }
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        return slash <= 0 ? (raw, null) : (raw[..slash], raw[(slash + 1)..].Trim() is { Length: > 0 } page ? page : null);
    }

    private async Task<SettingsAppState> SyncActiveSectionAsync(SettingsAppState next, bool resolveAutomaticModel = false)
    {
        var turn = Turn;
        var normalized = SettingsAppState.NormalizeSection(next.Section);
        var target = SubScreenOf(normalized, next.SubPage);
        if (target == "apps") { return await Apps.HydrateAsync(turn, next, State.SubPage, next.SubPage); }

        var user = await turn.TryReadUserSettingsAsync();
        var appearance = user is null ? null : await ResolveAppearanceAsync(turn, user);
        var managed = SettingsRules.ManagedControls(user?.Variables);
        return target switch
        {
            "devices" => next with { Devices = await Devices.HydrateAsync(turn, next.Devices, user) },
            "general" => next with
            {
                General = WithAppearancePreview(
                    await Appearance.HydrateAsync(turn, next.General, user),
                    appearance,
                    turn.Time.GetUtcNow()),
            },
            "connections" => next with
            {
                Connections = await Connections.HydrateAsync(turn, next.Connections, managed),
                Devices = await Devices.HydrateAsync(turn, next.Devices, user),
            },
            "models" => await HydrateModelsAndVaultAsync(turn, next, normalized, next.SubPage, user, resolveAutomaticModel),
            _ => next with { Workspace = await Workspace.HydrateAsync(turn, next.Workspace, normalized, user) },
        };
    }

    private async Task<SettingsAppState> HydrateModelsAndVaultAsync(
        SettingsTurn turn,
        SettingsAppState next,
        string normalized,
        string? subPage,
        UserSettingsState? user,
        bool resolveAutomaticModel)
    {
        var hydratedModels = await Models.HydrateAsync(turn, next.Models, normalized, subPage, user, resolveAutomaticModel);
        var pinVaultSnapshot = next.PinVaultSnapshot;
        if (PinVaultReader is not null && normalized is VaultSection.SectionId or "keys")
        {
            try
            {
                pinVaultSnapshot = await PinVaultReader.ReadAsync(CancellationToken.None, forceRefresh: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogDebug(ex, "Optional PinVault status read failed during Settings vault hydration.");
            }
        }

        return next with { Models = hydratedModels, PinVaultSnapshot = pinVaultSnapshot };
    }

    private static async Task<AppearanceSettings?> ResolveAppearanceAsync(SettingsTurn turn, UserSettingsState user)
    {
        if (turn.OptionalAppearance is { } resolver)
        {
            try { return await resolver.Read(); }
            catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IAppearanceSettings optional; projecting from os.settings."); }
        }

        return AppearanceSettingsMapping.From(user);
    }

    private static GeneralAppearanceState WithAppearancePreview(
        GeneralAppearanceState general,
        AppearanceSettings? appearance,
        DateTimeOffset now)
    {
        if (appearance is null) { return general; }
        var format = new UiFormat(appearance);
        return general with
        {
            ThemeMode = AppearanceSettingsMapping.Id(appearance.Mode),
            StylePreset = AppearanceSettingsMapping.Id(appearance.Preset),
            DesktopTone = AppearanceSettingsMapping.Id(appearance.Tone),
            Language = appearance.Language,
            TimeZone = appearance.TimeZone,
            DateFormat = appearance.DateFormat,
            DatePreview = format.Date(now),
            TimePreview = format.Time(now),
            TimeZoneLabel = format.TimeZoneLabel,
            LanguageNote = UiFormat.LanguageNote,
            Accent = appearance.Accent,
            Density = appearance.Density,
            Radius = appearance.Radius,
            Motion = appearance.Motion,
        };
    }

    private async Task RunAsync(Task<(SettingsAppState Next, SettingsActionResult Outcome)> action)
    {
        var (next, outcome) = await action;
        await ApplyOutcomeAsync(next, outcome);
    }

    private async Task ApplyOutcomeAsync(SettingsAppState basis, SettingsActionResult outcome)
    {
        if (outcome.Rejection is { } rejected) { await RejectAsync(basis, rejected); return; }

        var section = string.IsNullOrWhiteSpace(outcome.NavigateSection) ? basis.Section : NormalizeSection(outcome.NavigateSection);
        var moved = !string.Equals(section, State.Section, StringComparison.Ordinal)
            || (outcome.NavigateSubPage is not null && !string.Equals(outcome.NavigateSubPage, State.SubPage, StringComparison.Ordinal));
        var next = basis with
        {
            Section = section,
            SubPage = outcome.NavigateSubPage ?? (moved ? null : basis.SubPage),
            Sheet = outcome.NavigateSheet ?? (moved ? null : basis.Sheet),
            Status = string.IsNullOrWhiteSpace(outcome.Status) ? basis.Status : outcome.Status,
        };
        if (moved) { next = await SyncActiveSectionAsync(next); }
        await UpdateAsync(next);
    }

    private Task RejectAsync(Rejected rejection) => RejectAsync(State, rejection);

    private async Task RejectAsync(SettingsAppState basis, Rejected rejection)
    {
        await PublishEphemeral(rejection);
        await Show(basis with { LastRejection = rejection, Status = string.Join(" ", rejection.Messages) });
    }

    private Task UpdateAsync(SettingsAppState next) => Show(next with { LastRejection = null });
}
