using IntoChat.Access;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Capabilities.Connections.Requests;
using IntoChat.Host.Machine;
using IntoChat.Rules;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Apps.Settings.Sections;
using IntoChat.Modules.Devices;
using IntoChat.Capabilities.Connections;
using IntoChat.Modules.Infrastructure.Secrets.Contracts;
using IntoChat.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Apps.Settings;

internal interface ISettingsAppGrain : IScreen, IGrainWithStringKey;

[GrainType("app.settings")]
[OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed partial class SettingsApp : WorkbenchScreenBase<SettingsAppState>, ISettingsAppGrain
{
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;
    public const string AppName = BuiltInSoftware.Settings;
    public const string TogglePrefix = "app-toggle-";
    internal const string ConsentRefused = DevicesSettingsDomain.ConsentRefused;

    private SettingsCommandRouter Router { get; }
    private ILogger Log { get; }

    public SettingsApp() : this(new InMemoryPersistentState<SettingsAppState>()) { }

    public SettingsApp(
        BrainPreferenceStore? preferenceStore,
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
        IServiceProvider? services = null,
        ISecretVaultPort? secretVaultPort = null,
        IEnumerable<ICredentialVault>? credentialVaults = null,
        ILogger<SettingsApp>? logger = null,
        IHostHardwareStatusPort? hostHardwarePort = null,
        IMeshSettingsPort? meshSettingsPort = null)
        : this(
            new InMemoryPersistentState<SettingsAppState>(),
            preferenceStore, configuration, pendingStore, computeRouter, codeSandboxConsent, resourceConsent,
            engineeringConsent, openBrowser, brainOwners, connectionCommands, deviceFlow, secretBinder,
            connectorDefinitions, machineId, services, secretVaultPort, credentialVaults, logger, hostHardwarePort, meshSettingsPort)
    {
    }

    [ActivatorUtilitiesConstructor]
    public SettingsApp(
        [PersistentState("app-settings", "brain-state")] IPersistentState<SettingsAppState> state,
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
        IServiceProvider? services = null,
        ISecretVaultPort? secretVaultPort = null,
        IEnumerable<ICredentialVault>? credentialVaults = null,
        ILogger<SettingsApp>? logger = null,
        IHostHardwareStatusPort? hostHardwarePort = null,
        IMeshSettingsPort? meshSettingsPort = null)
        : base(state)
    {
        _ = brainOwners;
        Router = new SettingsCommandRouter(
            new AppearanceDomain(preferenceStore),
            new DevicesSettingsDomain(configuration, pendingStore, computeRouter, codeSandboxConsent, resourceConsent, engineeringConsent, openBrowser, hostHardwarePort, meshSettingsPort),
            new ConnectionsSettingsDomain(connectionCommands, deviceFlow, secretBinder, connectorDefinitions),
            new ModelsSettingsDomain(machineId, services, secretVaultPort, credentialVaults?.ToArray() ?? [], configuration, secretBinder),
            new WorkspaceSettingsDomain(),
            new AppsSettingsDomain(),
            hostHardwarePort);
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

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<SettingsApp>("settings", "2.1.0",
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
    public Rejected? LastRejection => State.LastRejection;
    public View Render() => PreviewView(State);
    private SettingsHost Sections { get; } = SettingsHost.Default;
    private SettingsTurn Turn => new(Caller, Clock, Brain, ResolveBrainId(), Log);
    private SettingsChildren ChildBuilders => new(
        static (key, label, isOn, cmd, enabled) => new Toggle(key, label, isOn, cmd ?? Sends(new SettingsSetToggle(key, isOn)), enabled),
        static (key, label, selectedId, options, cmd, enabled) => new Select(key, label, selectedId, options, cmd ?? Sends(new SettingsSelect(key)), enabled),
        SettingsControls.RenderForm,
        static (key, label, isOn, cmd, enabled) => new CheckBox(key, label, isOn, cmd ?? Sends(new SettingsSetToggle(key, isOn)), enabled));

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        if (Router.Models.MachineId is { Value.Length: > 0 } m) { await FollowOptionalAsync<IDevice, InstallChanged>($"devices/{m.Value}", Log); }
    }

    protected override Node RenderNode(SettingsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = NormalizeSection(state.Section);
        var pageId = SubScreenOf(normalized, state.SubPage) == "devices" ? "devices" : normalized;
        var ctx = new SettingsContext(state, state.General, ChildBuilders);
        var activeSlice = Sections.Render(pageId, ctx) ?? SettingsPageRenderer.Render(new SettingsPageModel("unavailable", "Settings", "This page is unavailable.", []), ctx);

        return SettingsShell.Render(state, activeSlice, state.LastRejection, ChildBuilders);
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
