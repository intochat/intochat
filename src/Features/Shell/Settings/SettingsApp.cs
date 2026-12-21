using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Requests;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Apps.Settings.Sections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Identity.Contracts.Connections;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using IntoChat.OS.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Apps.Settings;

[Neuron("app.settings")]
[OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed partial class SettingsApp : WorkbenchScreenBase<SettingsAppState>, IScreen, INavigatedTo<SettingsNavArgs>, INavigatedFrom
{
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;
    public const string AppName = ShippedApps.Settings;
    public const string TogglePrefix = "app-toggle-";
    internal const string ConsentRefused = DevicesSettingsDomain.ConsentRefused;

    private SettingsCommandRouter Router { get; }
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
        IBrainOwners? brainOwners = null,
        IConnectionCommands? connectionCommands = null,
        IOAuthDeviceFlow? deviceFlow = null,
        IConnectionSecretBinder? secretBinder = null,
        IReadOnlyList<ConnectorDefinition>? connectorDefinitions = null,
        MachineId? machineId = null,
        IBrainProviderKeyStatus? providerKeyStatus = null,
        ISecretVaultPort? secretVaultPort = null,
        IEnumerable<ICredentialVault>? credentialVaults = null,
        ILogger<SettingsApp>? logger = null,
        IHostHardwareStatusPort? hostHardwarePort = null,
        IMeshSettingsPort? meshSettingsPort = null,
        IntoChat.OS.Host.Custody.PinVault.PinVaultStatusReader? pinVaultStatusReader = null,
        IntoChat.OS.Host.Custody.PinVault.PinVaultProvisioner? pinVaultProvisioner = null)
    {
        var effectiveHostPort = hostHardwarePort ?? PinVaultHardwareStatusPort.TryCreate(pinVaultStatusReader, pinVaultProvisioner);
        Router = new SettingsCommandRouter(
            new AppearanceDomain(preferenceStore),
            new DevicesSettingsDomain(configuration, pendingStore, computeRouter, codeSandboxConsent, resourceConsent, engineeringConsent, openBrowser, effectiveHostPort, meshSettingsPort),
            new ConnectionsSettingsDomain(brainOwners, connectionCommands, deviceFlow, secretBinder, connectorDefinitions, effectiveHostPort),
            new ModelsSettingsDomain(machineId, providerKeyStatus, secretVaultPort, credentialVaults?.ToArray() ?? [], configuration, secretBinder),
            new WorkspaceSettingsDomain(),
            new AppsSettingsDomain(),
            effectiveHostPort);
        Log = (ILogger?)logger ?? NullLogger<SettingsApp>.Instance;
    }

    public static IReadOnlyList<string> Pillars => SettingsSearchIndex.Pillars;
    public static IReadOnlySet<string> AdvancedSectionIds => SettingsSearchIndex.AdvancedSectionIds;
    public static bool IsAdvancedSection(string? sectionId) => SettingsSearchIndex.IsAdvancedSection(sectionId);
    public static IReadOnlyList<SettingsSearchEntry> SearchIndex => SettingsSearchIndex.Entries;
    public static string NormalizeSection(string? section) => SettingsSearchIndex.NormalizeSection(section);
    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query) => SettingsSearchIndex.FilterSections(query);
    internal static string ToggleKey(string rowId) => TogglePrefix + Uri.EscapeDataString(rowId);
    internal static string SubScreenOf(string section, string? subPage) => SettingsCommandRouter.SubScreenOf(section, subPage);
    internal static (string? Section, string? SubPage) SplitSectionPath(string? raw) => SettingsCommandRouter.SplitSectionPath(raw);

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
        await FollowChildrenAsync<IComboBoxControl, DigitalBrain.UI.Commands.SelectionChanged>(
            SettingsControls.ThemeMode, SettingsControls.Language, SettingsControls.TimeZoneChoice, SettingsControls.DateFormatChoice,
            SettingsControls.StylePreset, SettingsControls.BarLayout, SettingsControls.AiStackPreset, SettingsControls.WebSearchProvider,
            SettingsControls.ReasoningEffort, SettingsControls.VoicePersona, SettingsControls.MemoryScope);
        await FollowChildrenAsync<IComboBoxControl, DigitalBrain.UI.Commands.SelectionChanged>([.. Enum.GetValues<ModelRole>().Select(SettingsControls.RoleKey)]);
        await FollowChild<ICheckBoxControl, DigitalBrain.UI.Commands.Toggled>(DangerSection.CancelInoFlowsKey);
        await FollowChildrenAsync<IFormControl, DigitalBrain.UI.Commands.Submitted>(SettingsControls.SubmittedFormKeys);
        await FollowChildrenAsync<IFormControl, DigitalBrain.UI.Commands.Submitted>([.. ProviderCredentialCatalog.All.Select(p => SettingsControls.ProviderKeyFormKey(p.Id))]);
        if (Router.Models.MachineId is { Value.Length: > 0 } m) { await FollowOptionalAsync<IDevice, InstallChanged>($"devices/{m.Value}", Log); }
        await FollowChildrenAsync<IToggleSwitchControl, DigitalBrain.UI.Commands.Toggled>(SettingsControls.NotificationToggleKeys);
    }

    async Task<DigitalBrain.Units.PublishedView?> IScreen.ReadChild(string path)
    {
        try { return await base.ReadChild(path); }
        catch (DigitalBrain.Units.ActivationRefusedException r) when (r.Reason == DigitalBrain.Units.ActivationRefusedException.UnknownChild)
        {
            var trimmed = path.StartsWith("./", StringComparison.Ordinal) ? path[2..] : path;
            if (!trimmed.Contains('/', StringComparison.Ordinal) && SettingsControls.IsKnownFormChildKey(trimmed) && IsAttached && Context.ClassOf("control.form") is not null)
            {
                return await Get<IScreen>(new NeuronId(Id.Brain, "control.form", ScreenExtensions.ChildAddress(Id, trimmed))).Read();
            }

            throw;
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<SettingsNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        ActiveTransition = ViewTransition.Normalize(arrival.Transition);
        await UpdateAsync(await SyncAsync(State.ApplyArrival(arrival.Args, ActiveTransition)));
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepart(departure.Force);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return departure.Force && State.HasUnsavedChanges ? UpdateAsync(State with { HasUnsavedChanges = false }) : Task.CompletedTask;
    }

    protected override Node Render(SettingsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = NormalizeSection(state.Section);
        var pageId = SubScreenOf(normalized, state.SubPage) == "devices" ? "devices" : normalized;
        var ctx = new SettingsContext(state, state.General, ChildBuilders);
        var activeSlice = Sections.Render(pageId, ctx) ?? SettingsPageRenderer.Render(new SettingsPageModel("unavailable", "Settings", "This page is unavailable.", []), ctx);
        if (string.Equals(pageId, VaultSection.SectionId, StringComparison.OrdinalIgnoreCase))
        {
            activeSlice = CredentialVaultProviders.AttachPinVaultStatusChips(activeSlice, state.PinVaultSnapshot);
        }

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

    private async Task DispatchCommandAsync(Signal request)
    {
        if (!Router.Handlers.TryGetValue(request.GetType(), out var handler)) { return; }
        var outcome = await handler.HandleAsync(Turn, State, request);
        if (outcome.Action is { } action && outcome.Next is { } basis) { await ApplyOutcomeAsync(basis, action); return; }
        if (outcome.Rejection is { } rej) { await RejectAsync(outcome.Next ?? State, rej); return; }
        if (outcome.Next is { } next) { await (outcome.ForceShow ? Show(next) : UpdateAsync(next)); }
    }

    private Task RejectAsync(Rejected rejection) => RejectAsync(State, rejection);
    private async Task RejectAsync(SettingsAppState basis, Rejected rejection) { await PublishEphemeral(rejection); await Show(basis with { LastRejection = rejection, Status = string.Join(" ", rejection.Messages) }); }
    private Task UpdateAsync(SettingsAppState next) => Show(next with { LastRejection = null });
}
