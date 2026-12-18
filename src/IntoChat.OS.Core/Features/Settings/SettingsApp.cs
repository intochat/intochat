/*
# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, app-setting, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Declarative System Settings shell for IntoChat OS.
Owns navigation (`SettingsAppState`) and delegates section hydration/signal routing to `SettingsSignalRouter`
and page rendering to `SettingsHost`.
*/
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI; using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings.Fields; using IntoChat.OS.Apps.Settings.Sections; using IntoChat.OS.Host.Custody.PinVault; using IntoChat.OS.Host.Webhooks;
using IntoChat.OS.Modules.AI.Models; using IntoChat.OS.Modules.Apps; using IntoChat.OS.Modules.Devices; using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries; using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts; using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Modules.Web; using IntoChat.OS.UI; using Microsoft.Extensions.Configuration; using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging; using Microsoft.Extensions.Logging.Abstractions; using Microsoft.Extensions.Options;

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

    private SettingsSignalRouter Router { get; }
    private ILogger Log { get; }

    public SettingsApp() : this(preferenceStore: null) { }

    [ActivatorUtilitiesConstructor]
    public SettingsApp(
        BrainPreferenceStore? preferenceStore = null, IConfiguration? configuration = null, IPendingDeviceEnrollmentStore? pendingStore = null,
        IConnectedComputeRouter? computeRouter = null, IClientCodeSandboxConsent? codeSandboxConsent = null, IClientResourceConsent? resourceConsent = null,
        IClientEngineeringConsent? engineeringConsent = null, Action<Uri>? openBrowser = null, TunnelSwitch? tunnel = null, IBrainOwners? brainOwners = null,
        IConnectionCommands? connectionCommands = null, IOAuthDeviceFlow? deviceFlow = null, IConnectionSecretBinder? secretBinder = null,
        IReadOnlyList<ConnectorDefinition>? connectorDefinitions = null, MachineId? machineId = null, IBrainProviderKeyStatus? providerKeyStatus = null,
        ISecretVaultPort? secretVaultPort = null, IEnumerable<ICredentialVault>? credentialVaults = null, IOptions<WebModuleOptions>? webOptions = null,
        ILogger<SettingsApp>? logger = null, PinVaultStatusReader? pinVaultStatusReader = null, PinVaultProvisioner? pinVaultProvisioner = null,
        IntoChat.Mesh.Domain.DynamicMeshTrustStore? meshTrustStore = null, IntoChat.Mesh.Domain.UserspaceWireGuardTunnelSupervisor? tunnelSupervisor = null,
        IntoChat.Mesh.Domain.StunHolePuncher? stunPuncher = null)
    {
        var vaultArray = credentialVaults?.ToArray() ?? [];
        var receiver = vaultArray.OfType<PinnedSecretReceiverVault>().FirstOrDefault();
        var reader = pinVaultStatusReader ?? (receiver is not null ? new PinVaultStatusReader(receiver, configuration) : null);
        var provisioner = pinVaultProvisioner ?? (reader is not null ? new PinVaultProvisioner(configuration, statusReader: reader) : null);
        Router = new SettingsSignalRouter(
            new AppearanceDomain(preferenceStore),
            new DevicesSettingsDomain(configuration, pendingStore, computeRouter, codeSandboxConsent, resourceConsent, engineeringConsent, openBrowser, meshTrustStore, tunnelSupervisor, stunPuncher),
            new ConnectionsSettingsDomain(tunnel, brainOwners, connectionCommands, deviceFlow, secretBinder, connectorDefinitions),
            new ModelsSettingsDomain(machineId, providerKeyStatus, secretVaultPort, vaultArray, webOptions, configuration, secretBinder),
            new WorkspaceSettingsDomain(),
            new AppsSettingsDomain(),
            reader,
            provisioner);
        Log = (ILogger?)logger ?? NullLogger<SettingsApp>.Instance;
    }

    public static IReadOnlyList<string> Pillars => SettingsSearchIndex.Pillars;
    public static IReadOnlySet<string> AdvancedSectionIds => SettingsSearchIndex.AdvancedSectionIds;
    public static bool IsAdvancedSection(string? sectionId) => SettingsSearchIndex.IsAdvancedSection(sectionId);
    public static IReadOnlyList<SettingsSearchEntry> SearchIndex => SettingsSearchIndex.Entries;
    public static string NormalizeSection(string? section) => SettingsSearchIndex.NormalizeSection(section);
    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query) => SettingsSearchIndex.FilterSections(query);
    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);
    internal static string SubScreenOf(string section, string? subPage) => SettingsSignalRouter.SubScreenOf(section, subPage);
    internal static (string? Section, string? SubPage) SplitSectionPath(string? raw) => SettingsSignalRouter.SplitSectionPath(raw);

    public static AppBundle Bundle => AppBundle.FromScreen<SettingsApp>("settings", "2.1.0",
        description: "Your preferences, AI models, connections, and workspace controls.",
        operations: [
            new("open", "Show Settings on the section requested (General when empty or unknown)."), new("read", "Publish the current preferences to {app}/preferences."),
            new("refresh-connections", "Refresh your connected accounts and available integrations."), new("save-preferences", "Save display name and appearance preferences, checking for unsaved conflicts."),
            new("reload-preferences", "Discard unsaved edits and reload your stored preferences."), new("reconcile-preferences", "Refresh unchanged fields from stored preferences while keeping unsaved edits."),
            new("navigate", "Open the settings section (and sub-page) named by Input."), new("go-back", "Return to the previous settings page."),
            new("export-brain", "Export a portable backup archive of your workspace settings and profile."), new("import-brain", "Restore a portable backup archive into your workspace settings and profile."),
            new("set-variable", "Save or update a workspace configuration variable."), new("set-budget", "Update your 30-day monthly compute spend cap."),
            new("connection-probe", "Check the health of a connected integration."), new("connection-disconnect", "Disconnect a connected integration from your workspace."),
            new("device-flow-start", "Start a browser sign-in flow for a connected service."), new("device-flow-complete", "Complete a pending browser sign-in flow."),
            new("mcp-add", "Connect an external tool server to your workspace."), new("mcp-remove", "Disconnect an external tool server from your workspace."),
            new("app-setting", "Change a setting on an app's page under Settings > Apps."),
        ]);

    protected override string Title => State.Title;
    public new SettingsAppState State => base.State;
    public new Rejected? LastRejection => State.LastRejection ?? base.LastRejection;
    public View Render() => PreviewView(State);
    private SettingsHost Sections { get; } = SettingsHost.Default;
    private SettingsTurn Turn => new(Context, Brain, ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in SettingsApp.")), Log);
    private SettingsChildren ChildBuilders => new(Child<IToggleSwitchControl, ToggleSwitchProps>, Child<IComboBoxControl, ComboBoxProps>, Child<IFormControl, FormProps>, Child<ICheckBoxControl, CheckBoxProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        foreach (var k in new[] { SettingsControls.ThemeMode, SettingsControls.Language, SettingsControls.TimeZoneChoice, SettingsControls.DateFormatChoice, SettingsControls.StylePreset, SettingsControls.BarLayout, SettingsControls.AiStackPreset, SettingsControls.WebSearchProvider, SettingsControls.ReasoningEffort, SettingsControls.VoicePersona, SettingsControls.MemoryScope })
        { await FollowChild<IComboBoxControl, SelectionChanged>(k); }
        foreach (var role in Enum.GetValues<ModelRole>()) { await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.RoleKey(role)); }
        await FollowChild<ICheckBoxControl, Toggled>(DangerSection.CancelInoFlowsKey);
        foreach (var f in SettingsControls.SubmittedFormKeys) { await FollowChild<IFormControl, Submitted>(f); }
        foreach (var p in ProviderCredentialCatalog.All) { await FollowChild<IFormControl, Submitted>(SettingsControls.ProviderKeyFormKey(p.Id)); }
        if (Router.Models.MachineId is { Value.Length: > 0 } m) { await FollowOptionalAsync<IDevice, InstallChanged>($"devices/{m.Value}", Log); }
        foreach (var key in SettingsControls.NotificationToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
    }

    async Task<DigitalBrain.Units.PublishedView?> IScreen.ReadChild(string path)
    {
        try { return await base.ReadChild(path); }
        catch (DigitalBrain.Units.ActivationRefusedException r) when (r.Reason == DigitalBrain.Units.ActivationRefusedException.UnknownChild)
        {
            var trimmed = path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
            if (!trimmed.Contains('/', StringComparison.Ordinal) && SettingsControls.IsKnownFormChildKey(trimmed) && IsAttached && Context.ClassOf("control.form") is not null)
            { return await Get<IScreen>(new NeuronId(Id.Brain, "control.form", ScreenExtensions.ChildAddress(Id, trimmed))).Read(); }
            throw;
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<SettingsNavArgs> arrival, CancellationToken cancellationToken = default) { ArgumentNullException.ThrowIfNull(arrival); ActiveTransition = ViewTransition.Normalize(arrival.Transition); await UpdateAsync(await SyncAsync(State.ApplyArrival(arrival.Args, ActiveTransition))); }
    public Rule CanNavigateFrom(NavigationDeparture departure) { ArgumentNullException.ThrowIfNull(departure); return State.CanDepart(departure.Force); }
    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default) { ArgumentNullException.ThrowIfNull(departure); return departure.Force && State.HasUnsavedChanges ? UpdateAsync(State with { HasUnsavedChanges = false }) : Task.CompletedTask; }

    [On] public async Task Open(SettingsOpen r) { ArgumentNullException.ThrowIfNull(r); var (req, sub) = SplitSectionPath(r.Section); await UpdateAsync(await SyncAsync(State with { Section = string.IsNullOrWhiteSpace(req) ? State.Section : NormalizeSection(req), SubPage = sub, Sheet = null, Title = "Settings", Status = "Settings" }, true)); }
    [On] public async Task Read(SettingsRead r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State)); }
    [On] public async Task Navigate(SettingsNavigate r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State.Navigate(r.Section, r.SubPage, r.Sheet, r.SearchQuery))); }
    [On] public async Task GoBack(SettingsGoBack r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await SyncAsync(State.GoBack())); }
    [On] public Task ClearSearch(SettingsClearSearch r) { ArgumentNullException.ThrowIfNull(r); return UpdateAsync(State.Filter("")); }
    [On] public Task Filter(SettingsFilter r) { ArgumentNullException.ThrowIfNull(r); return UpdateAsync(State.Filter(r.Value?.Trim() ?? "")); }
    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });
    [On] public Task ReloadPreferences(SettingsReloadPreferences _) => RunAsync(Router.Appearance.ReloadPreferencesAsync(Turn, State));
    [On] public Task SavePreferences(SettingsSavePreferences r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Appearance.SavePreferencesAsync(Turn, State, r)); }
    [On] public Task ExportBrain(SettingsExportBrain _) => RunAsync(Router.Danger.ExportBrainAsync(Turn, State));
    [On] public Task ImportBrain(SettingsImportBrain r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Danger.ImportBrainAsync(Turn, State, r)); }
    [On] public Task StopIno(SettingsStopIno r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Danger.StopInoAsync(Turn, State, r)); }
    [On] public Task DismissStopIno(SettingsDismissStopIno _) => UpdateAsync(State with { General = State.General with { ConfirmingInoStop = false } });
    [On] public Task ResumeIno(SettingsResumeIno _) => RunAsync(Router.Danger.ResumeInoAsync(Turn, State));
    [On] public Task RefreshDevices(SettingsRefreshDevices _) => RunAsync(Router.Devices.RefreshAsync(Turn, State));
    [On] public Task SubmitPairing(SettingsSubmitPairing r) { ArgumentNullException.ThrowIfNull(r); return PairDevice(new SettingsPairDevice(DevicesSettingsDomain.FormField(r.Values, "server"), DevicesSettingsDomain.FormField(r.Values, "code"))); }
    [On] public Task LaunchBrowserPairing(SettingsLaunchBrowserPairing r) { ArgumentNullException.ThrowIfNull(r); var (n, o) = Router.Devices.LaunchBrowserPairing(Turn, State, r); return ApplyOutcomeAsync(n, o); }
    [On] public Task ToggleManualPairing(SettingsToggleManualPairing _) => ApplyOutcomeAsync(State with { Devices = State.Devices.ToggleManualPairing() }, new SettingsActionResult("Toggled manual pairing."));
    [On] public Task PairDevice(SettingsPairDevice r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.PairDeviceAsync(Turn, State, r)); }
    [On] public Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment _) => RunAsync(Router.Devices.ConfirmPendingEnrollmentAsync(Turn, State));
    [On] public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment _) { var (n, o) = Router.Devices.CancelPendingEnrollment(State); return ApplyOutcomeAsync(n, o); }
    [On] public Task DisconnectDevice(SettingsDisconnectDevice _) => RunAsync(Router.Devices.DisconnectDeviceAsync(Turn, State));
    [On] public Task MintEnrollmentCode(SettingsMintEnrollmentCode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.MintEnrollmentCodeAsync(Turn, State, r)); }
    [On] public Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RevokeEnrolledDeviceAsync(Turn, State, r)); }
    [On] public Task SetDeviceConsent(SettingsSetDeviceConsent r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.SetDeviceConsentAsync(Turn, State, r)); }
    [On] public Task UpdateGpuSharePolicy(SettingsUpdateGpuSharePolicy r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.UpdateGpuSharePolicyAsync(Turn, State, r)); }
    [On] public Task StartNvidiaPairPin(SettingsStartNvidiaPairPin r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.StartNvidiaPairPinAsync(Turn, State, r)); }
    [On] public Task CompleteNvidiaPairPin(SettingsCompleteNvidiaPairPin r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.CompleteNvidiaPairPinAsync(Turn, State, r)); }
    [On] public Task RemoveNvidiaPairNode(SettingsRemoveNvidiaPairNode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RemoveNvidiaPairNodeAsync(Turn, State, r)); }
    [On] public Task RevokeMeshPeer(SettingsRevokeMeshPeer r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.RevokeMeshPeerAsync(Turn, State, r)); }
    [On] public Task CheckSystemUpdate(SettingsCheckSystemUpdate _) => RunAsync(Router.Devices.CheckSystemUpdateAsync(Turn, State));
    [On] public Task StageSystemUpdate(SettingsStageSystemUpdate _) => RunAsync(Router.Devices.StageSystemUpdateAsync(Turn, State));
    [On] public Task RebootIntoUpdate(SettingsRebootIntoUpdate _) => RunAsync(Router.Devices.RebootIntoUpdateAsync(Turn, State));
    [On] public Task RunSiliconSelfTest(SettingsRunSiliconSelfTest _) => RunAsync(Router.Devices.RunSiliconSelfTestAsync(Turn, State));
    [On] public Task GenerateSovereignMeshInvite(SettingsGenerateSovereignMeshInvite r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.GenerateSovereignMeshInviteAsync(Turn, State, r)); }
    [On] public Task AcceptSovereignMeshInvite(SettingsAcceptSovereignMeshInvite r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.AcceptSovereignMeshInviteAsync(Turn, State, r)); }
    [On] public Task ConfigureIntoChatCloudMode(SettingsConfigureIntoChatCloudMode r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.ConfigureIntoChatCloudModeAsync(Turn, State, r)); }
    [On] public Task SyncIntoChatCloud(SettingsSyncIntoChatCloud r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Devices.SyncIntoChatCloudAsync(Turn, State, r)); }
    [On] public async Task UnlockPinVaultGui(SettingsUnlockPinVaultGui r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await Router.HandleUnlockPinVaultGuiAsync(Turn, State, r)); }
    [On] public async Task MigratePinVaultLegacy(SettingsMigratePinVaultLegacy r) { ArgumentNullException.ThrowIfNull(r); await UpdateAsync(await Router.HandleMigratePinVaultLegacyAsync(Turn, State, r)); }
    [On] public Task RefreshConnections(SettingsRefreshConnections r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.RefreshConnectionsAsync(Turn, State, r)); }
    [On] public Task StartDeviceFlow(SettingsStartDeviceFlow r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.StartDeviceFlowAsync(Turn, State, r)); }
    [On] public Task CompleteDeviceFlow(SettingsCompleteDeviceFlow r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.CompleteDeviceFlowAsync(Turn, State, r)); }
    [On] public Task ProbeConnection(SettingsProbeConnection r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.ProbeConnectionAsync(Turn, State, r)); }
    [On] public Task DisconnectConnection(SettingsDisconnectConnection r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.DisconnectConnectionAsync(Turn, State, r)); }
    [On] public Task McpAdd(SettingsMcpAdd r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.McpAddAsync(Turn, State, r)); }
    [On] public Task McpRemove(SettingsMcpRemove r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Connections.McpRemoveAsync(Turn, State, r)); }
    [On] public async Task OnSetConflictPolicy(SettingsSetConflictPolicy r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.HandleSetConflictPolicyAsync(Turn, State, r); if (rej is not null) { await RejectAsync(rej); } else { await UpdateAsync(n); } }
    [On] public Task SetBudget(SettingsSetBudget r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Models.SetBudgetAsync(Turn, State, r)); }
    [On] public async Task OnInstallChanged(InstallChanged? c) { if (c is not null) { await Show(await Router.Models.HandleInstallChangedAsync(Turn, State)); } }
    [On] public Task SetVariable(SettingsSetVariable r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.SetVariableAsync(Turn, State, r)); }
    [On] public async Task MintFriendCode(SettingsMintFriendCode _) => await UpdateAsync(await Router.Workspace.MintFriendCodeAsync(Turn, State));
    [On] public async Task RedeemFriendCode(SettingsRedeemFriendCode r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.Workspace.RedeemFriendCodeAsync(Turn, State, r); if (rej is not null) { await RejectAsync(n, rej); } else { await UpdateAsync(n); } }
    [On] public async Task Unfriend(SettingsUnfriend r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.Workspace.UnfriendAsync(Turn, State, r); if (rej is not null) { await RejectAsync(n, rej); } else { await UpdateAsync(n); } }
    [On] public Task LookupHandle(SettingsLookupHandle r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.LookupHandleAsync(Turn, State, r)); }
    [On] public Task SetFriendPermission(SettingsSetFriendPermission r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Workspace.SetFriendPermissionAsync(Turn, State, r)); }
    [On] public async Task ApplyAppSetting(SettingsAppSettingApply a) { ArgumentNullException.ThrowIfNull(a); if (await Router.Apps.ApplyAppSettingAsync(Turn, State, a.App, new AppSettingChange(a.RowId, a.On)) is { } n) { await UpdateAsync(n); } }
    [On] public Task AppFilter(SettingsAppFilter f) { ArgumentNullException.ThrowIfNull(f); return Show(State with { Apps = State.Apps with { ToolQuery = f.Value?.Trim() ?? "" } }); }
    [On] public Task AppToggleSchema(SettingsAppToggleSchema t) { ArgumentNullException.ThrowIfNull(t); return Show(State with { Apps = State.Apps.ToggleOpenSchema(t.RowId) }); }
    [On] public async Task MemorySearch(SettingsMemorySearch s) { ArgumentNullException.ThrowIfNull(s); await Show(await Router.Apps.MemorySearchAsync(Turn, State, s.Value)); }
    [On] public Task MemorySetScope(SettingsMemorySetScope s) { ArgumentNullException.ThrowIfNull(s); return Show(State with { Apps = State.Apps.SetMemoryScope(s.Scope) }); }
    [On] public Task MemoryBeginEdit(SettingsMemoryBeginEdit e) { ArgumentNullException.ThrowIfNull(e); return Show(State with { Apps = State.Apps.ToggleMemoryEdit(e.ItemId) }); }
    [On] public Task MemoryCancelEdit(SettingsMemoryCancelEdit _) => Show(State with { Apps = State.Apps with { MemoryEditingId = null, Error = null } });
    [On] public Task MemoryClearExport(SettingsMemoryClearExport _) => Show(State with { Apps = State.Apps with { MemoryExportJson = null } });
    [On] public Task MemoryClearInput(SettingsMemoryClearInput i) { ArgumentNullException.ThrowIfNull(i); return Show(State with { Apps = State.Apps with { MemoryClearConfirmation = i.Value ?? "" } }); }
    [On] public Task MemorySaveRule(SettingsMemorySaveRule r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemorySaveRuleAsync(Turn, State, r)); }
    [On] public Task MemorySaveFact(SettingsMemorySaveFact r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemorySaveFactAsync(Turn, State, r)); }
    [On] public Task MemoryDelete(SettingsMemoryDelete r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemoryDeleteAsync(Turn, State, r)); }
    [On] public Task MemoryUndoDelete(SettingsMemoryUndoDelete _) => RunAsync(Router.Apps.MemoryUndoDeleteAsync(Turn, State));
    [On] public Task MemoryExport(SettingsMemoryExport _) => RunAsync(Router.Apps.MemoryExportAsync(Turn, State));
    [On] public Task MemoryBulkClear(SettingsMemoryBulkClear r) { ArgumentNullException.ThrowIfNull(r); return RunAsync(Router.Apps.MemoryBulkClearAsync(Turn, State, r)); }
    [On] public async Task OnSetAppearance(SettingsSetAppearance r) { ArgumentNullException.ThrowIfNull(r); if (await Router.Appearance.ApplyAppearanceAsync(Turn, r)) { await UpdateAsync((await SyncAsync(State)) with { Status = "Appearance updated." }); } }
    [On] public async Task OnSetToggle(SettingsSetToggle r) { ArgumentNullException.ThrowIfNull(r); if (await Router.HandleSetToggleAsync(Turn, State, r) is { } n) { await Show(n); } }
    [On] public async Task OnInlineSave(SettingsInlineSave r) { ArgumentNullException.ThrowIfNull(r); var (n, o, rej) = await Router.HandleInlineSaveAsync(Turn, State, r); if (o is not null && n is not null) { await ApplyOutcomeAsync(n, o); } else if (rej is not null) { await RejectAsync(n ?? State, rej); } else if (n is not null) { await Show(n); } }
    [On] public async Task OnSubmitForm(SettingsSubmitForm r) { ArgumentNullException.ThrowIfNull(r); var (n, o, rej) = await Router.HandleSubmitFormAsync(Turn, State, r); if (o is not null && n is not null) { await ApplyOutcomeAsync(n, o); } else if (rej is not null) { await RejectAsync(n ?? State, rej); } else if (n is not null) { await Show(n); } }
    [On] public async Task OnToggled(Toggled t) { ArgumentNullException.ThrowIfNull(t); if (await Router.HandleToggledAsync(Turn, State, SignalChild ?? "", t.IsOn) is { } n) { await Show(n); } }
    [On] public async Task OnSelectionChanged(SelectionChanged c) { ArgumentNullException.ThrowIfNull(c); var k = SignalChild; if (k is SettingsControls.ThemeMode or SettingsControls.Language or SettingsControls.TimeZoneChoice or SettingsControls.DateFormatChoice or SettingsControls.StylePreset or SettingsControls.BarLayout) { if (AppearanceDomain.BuildSelectionSave(State.General, k, c.Id) is { } s) { await SavePreferences(s); } return; } if (string.Equals(k, SettingsControls.MemoryScope, StringComparison.Ordinal)) { await MemorySetScope(new SettingsMemorySetScope(c.Id)); return; } var (n, rej) = await Router.Models.HandleSelectionChangedAsync(Turn, State, k, c.Id); if (rej is not null) { await RejectAsync(rej); } else if (n is not null) { await Show(n); } }
    [On] public async Task OnSubmitted(Submitted s) { ArgumentNullException.ThrowIfNull(s); var f = SignalChild; if (f is SettingsControls.GitHubPat or SettingsControls.MunclyConnect or SettingsControls.McpAddForm) { await RunAsync(Router.Connections.HandleSubmittedAsync(Turn, State, f, s)); } else if (f == SettingsControls.InferenceNodeAddForm) { await RunAsync(Router.Models.ConnectInferenceNodeAsync(Turn, State, s)); } else if (f == SettingsControls.ApiKeys || SettingsControls.IsProviderKeyFormKey(f)) { await Show(await Router.Models.SealApiKeysAsync(Turn, State, s.SecretRefs)); } }
    [On] public async Task OnSubmitSheet(SettingsSubmitSheet r) { ArgumentNullException.ThrowIfNull(r); var (n, rej) = await Router.HandleSubmitSheetAsync(Turn, State, r); if (rej is not null) { await RejectAsync(n, rej); } else { await UpdateAsync(n); } }

    protected override Node Render(SettingsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = NormalizeSection(state.Section);
        var pageId = SubScreenOf(normalized, state.SubPage) == "devices" ? "devices" : normalized;
        var ctx = new SettingsContext(state, state.General, ChildBuilders);
        var activeSlice = Sections.Render(pageId, ctx) ?? SettingsPageRenderer.Render(new SettingsPageModel("unavailable", "Settings", "This page is unavailable.", []), ctx);
        if (string.Equals(pageId, VaultSection.SectionId, StringComparison.OrdinalIgnoreCase)) { activeSlice = CredentialVaultProviders.AttachPinVaultStatusChips(activeSlice, state.PinVaultSnapshot); }
        return SettingsShell.Render(state, activeSlice, state.LastRejection ?? base.LastRejection, ChildBuilders);
    }

    private Task<SettingsAppState> SyncAsync(SettingsAppState next, bool resolveAutomaticModel = false) => Router.SyncActiveSectionAsync(Turn, State, next, resolveAutomaticModel);
    private async Task RunAsync(Task<(SettingsAppState Next, SettingsActionResult Outcome)> action) { var (n, o) = await action; await ApplyOutcomeAsync(n, o); }
    private async Task ApplyOutcomeAsync(SettingsAppState basis, SettingsActionResult outcome)
    {
        if (outcome.Rejection is { } rejected) { await RejectAsync(basis, rejected); return; }
        var section = string.IsNullOrWhiteSpace(outcome.NavigateSection) ? basis.Section : NormalizeSection(outcome.NavigateSection);
        var moved = !string.Equals(section, State.Section, StringComparison.Ordinal) || (outcome.NavigateSubPage is not null && !string.Equals(outcome.NavigateSubPage, State.SubPage, StringComparison.Ordinal));
        var next = basis with { Section = section, SubPage = outcome.NavigateSubPage ?? (moved ? null : basis.SubPage), Sheet = outcome.NavigateSheet ?? (moved ? null : basis.Sheet), Status = string.IsNullOrWhiteSpace(outcome.Status) ? basis.Status : outcome.Status };
        if (moved) { next = await SyncAsync(next); }
        await UpdateAsync(next);
    }
    private Task RejectAsync(Rejected rejection) => RejectAsync(State, rejection);
    private async Task RejectAsync(SettingsAppState basis, Rejected rejection) { await PublishEphemeral(rejection); await Show(basis with { LastRejection = rejection, Status = string.Join(" ", rejection.Messages) }); }
    private Task UpdateAsync(SettingsAppState next) => Show(next with { LastRejection = null });
}
