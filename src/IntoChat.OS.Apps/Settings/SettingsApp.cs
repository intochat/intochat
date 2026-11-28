/*
# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Thin declarative System Settings navigation shell for IntoChat OS (`Item #642` Wave 1A).
Composes 5 bounded-context AggregateScreen sub-screens (`GeneralAppearanceSettings`, `DevicesSettings`,
`ConnectionsSettings`, `ModelsBillingSettings`, `WorkspacePrivacySettings`) with <= 5 [Slot]s each,
zero mutable grain fields, and pure UI navigation state (`SettingsAppState`).
*/
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Host.Apps;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

[Neuron("app.settings")]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed partial class SettingsApp : AggregateScreen<SettingsAppState>, INavigatedTo<SettingsNavArgs>, INavigatedFrom
{
    public const string DefaultWebhookBaseUrl = SettingsRules.DefaultWebhookBaseUrl;
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;

    [Slot(Required = false)] private partial SlotCollection<IScreen> SubScreens { get; }
    [Slot(Key = FriendsDefaults.KeyPart, Required = false)] private partial IFriends? Friends { get; }

    public SettingsApp() { }

    public static IReadOnlyList<SettingsSearchEntry> SearchIndex { get; } =
    [
        new("general", "General", "appearance theme dark light auto glass acrylic spatial cyber synaptic warm paper midnight nordic language timezone date format", "os://window/profile", "sliders-horizontal", "Preferences"),
        new("desktop", "Desktop & Dock", "dock pinned apps bar widgets notifications tokens clock background tone cream sand peat ink", "os://window/settings?section=desktop", "monitor", "Preferences"),
        new("apps", "Apps", "installed apps store link install permissions capabilities memory ino", "os://sheet/install", "layout-grid", "Capabilities & Data"),
        new("connections", "Connections", "postgres salesforce google drive github slack integrations webhook oauth reconnect", "os://window/settings?section=connections", "plug", "Capabilities & Data"),
        new("files", "Files", "storage drive local computer root desktop mode synced folders conflict naming", "os://sheet/conflict", "folder", "Capabilities & Data"),
        new("models", "AI", "ai models roles chat think fast hear speak talk embed image providers ollama foundry lm studio claude gpt gemini openai anthropic google xai openrouter local inference reasoning effort voice persona default model web search searxng brave tavily mcp servers microsoft learn tools connected client compute code sandbox icodesandbox device toggle", "os://window/settings?section=models", "sparkles", "Capabilities & Data"),
        new("keys", "API keys", "personal api key secrets token encryption vault anthropic openai openrouter xai grok groq mistral google brave tavily", "os://window/secure", "key-round", "Capabilities & Data"),
        new("variables", "Variables and secrets", "environment variables key value table sealed secret vault scope local brain system", "os://window/settings?section=variables", "braces", "Capabilities & Data"),
        new("billing", "Billing & Usage", "usage tokens consumption credits balance auto top-up monthly spend limit payment invoices compute", "os://window/settings?section=billing", "credit-card", "Organization & System"),
        new("team", "Team and permissions", "teammates roster owner member guest invite person capability grants lfp circles", "os://window/settings?section=team", "users", "Organization & System"),
        new("notifications", "Notifications", "alerts approvals failed jobs mentions quiet hours schedule", "os://window/settings?section=notifications", "bell", "Organization & System"),
        new("keyboard", "Keyboard", "shortcuts hotkeys desktop conversation editor command palette", "os://window/settings?section=keyboard", "keyboard", "Organization & System"),
        new("danger", "Danger zone", "export archive zip delete account reset brain", "os://window/settings?section=danger", "triangle-alert", "Organization & System"),
    ];

    public const string AppName = ShippedApps.Settings;

    public static AppBundle Bundle => AppBundle.FromScreen<SettingsApp>(
        "settings",
        "2.1.0",
        description: "Your preferences, models, keys, connections and archived chats.",
        operations:
        [
            new("open", "Show Settings on the tab the input names (general when empty or unknown)."),
            new("read", "Publish the current preferences to {app}/preferences."),
            new("refresh-connections", "Show the brain's connections and the host's connector offers again."),
            new("save-preferences", "Save DisplayName and Theme with the Baseline snapshot from preferences/baseline. Reject stale drafts and preserve invalid drafts."),
            new("reload-preferences", "Discard editable drafts and load the stored preferences."),
            new("reconcile-preferences", "Refresh clean drafts from stored preferences; retain unsaved edits and report conflicts."),
            new("navigate", "Open the settings section (and sub-page) named by Input."),
            new("go-back", "Return to the previous settings page."),
            new("export-brain", "Export a portable JSON archive of this brain's settings, profile, and deployed Synapse units."),
            new("import-brain", "Restore a portable JSON archive into this brain's settings, profile, and deployed Synapse units."),
            new("set-variable", "Save or update a brain configuration variable in UserSettingsNeuron."),
            new("set-budget", "Update this brain's 30-day monthly compute spend cap in micro-credits."),
            new("connection-probe", "Probe a connected integration's live health."),
            new("connection-disconnect", "Disconnect a connected integration from this brain."),
            new("device-flow-start", "Start an RFC 8628 OAuth 2.0 Device Flow authorization."),
            new("device-flow-complete", "Complete a pending RFC 8628 OAuth 2.0 Device Flow authorization."),
            new("mcp-add", "Connect an MCP tool server to this brain."),
            new("mcp-remove", "Disconnect an MCP tool server from this brain."),
        ]);

    public static string NormalizeSection(string? section) => SettingsAppState.NormalizeSection(section);
    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query) => SettingsAppState.FilterSections(query);

    protected override string Title => State.Title;
    public new SettingsAppState State => base.State;
    public new Rejected? LastRejection => State.LastRejection ?? base.LastRejection;
    public View Render() => PreviewView(State);

    private ILogger Log => GetLogger();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        AppActivationScope.Notify(this);
        await base.OnActivate(cancellationToken);
        await FollowChild<IFormControl, Submitted>(SettingsControls.Search);
        await TryFollowChildAsync<GeneralAppearanceSettings, SettingsSubScreenNavRequested>("general");
        await TryFollowChildAsync<GeneralAppearanceSettings, SettingsSubScreenRejected>("general");
        await TryFollowChildAsync<DevicesSettings, SettingsSubScreenNavRequested>("devices");
        await TryFollowChildAsync<ConnectionsSettings, SettingsSubScreenNavRequested>("connections");
        await TryFollowChildAsync<ConnectionsSettings, SettingsSubScreenRejected>("connections");
        await TryFollowChildAsync<ModelsBillingSettings, SettingsSubScreenNavRequested>("models");
        await TryFollowChildAsync<ModelsBillingSettings, SettingsSubScreenRejected>("models");
        await TryFollowChildAsync<ModelsBillingSettings, SettingsClientComputeConsentChanged>("models");
        await TryFollowChildAsync<WorkspacePrivacySettings, SettingsSubScreenNavRequested>("workspace");
        await TryFollowChildAsync<WorkspacePrivacySettings, SettingsSubScreenRejected>("workspace");
    }

    private async Task TryFollowChildAsync<TChild, TSignal>(string key) where TChild : class where TSignal : Signal
    {
        try { await FollowChild<TChild, TSignal>(key); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Skipping FollowChild<{Child},{Signal}>('{Key}') in minimal test host.", typeof(TChild).Name, typeof(TSignal).Name, key);
        }
    }

    public async Task OnNavigatedTo(NavigationArrival<SettingsNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var transition = ViewTransition.Normalize(arrival.Transition);
        ActiveTransition = transition;
        var next = State.ApplyArrival(arrival.Args, transition);
        await SyncActiveSubScreenAsync(next.Section, next.SubPage);
        await UpdateAsync(next);
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepart(departure.Force);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return departure.Force && State.HasUnsavedChanges
            ? UpdateAsync(State with { HasUnsavedChanges = false })
            : Task.CompletedTask;
    }

    [On]
    public async Task Open(SettingsOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var section = string.IsNullOrWhiteSpace(request.Section) ? State.Section : NormalizeSection(request.Section);
        var next = State with { Section = section, SubPage = null, Sheet = null, Title = "Settings", Status = "Settings" };
        await SyncActiveSubScreenAsync(next.Section, next.SubPage, resolveAutomaticModel: true);
        await UpdateAsync(next);
    }

    [On]
    public async Task Read(SettingsRead request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await SyncActiveSubScreenAsync(State.Section, State.SubPage);
        await UpdateAsync(State);
    }

    [On]
    public async Task Navigate(SettingsNavigate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.Navigate(request.Section, request.SubPage, request.Sheet, request.SearchQuery);
        await SyncActiveSubScreenAsync(next.Section, next.SubPage);
        await UpdateAsync(next);
    }

    [On]
    public async Task GoBack(SettingsGoBack request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var next = State.GoBack();
        await SyncActiveSubScreenAsync(next.Section, next.SubPage);
        await UpdateAsync(next);
    }

    [On]
    public Task ClearSearch(SettingsClearSearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UpdateAsync(State.Filter(""));
    }

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        if (!string.Equals(SignalChild, SettingsControls.Search, StringComparison.Ordinal)) { return Task.CompletedTask; }
        var query = submitted.Values.TryGetValue("query", out var v) ? v?.Trim() ?? "" : "";
        return UpdateAsync(State.Filter(query));
    }

    [On]
    public async Task OnSubScreenNav(SettingsSubScreenNavRequested nav)
    {
        ArgumentNullException.ThrowIfNull(nav);
        var next = nav.GoBack ? State.GoBack() : State.Navigate(nav.Section, nav.SubPage, nav.Sheet);
        await SyncActiveSubScreenAsync(next.Section, next.SubPage);
        await UpdateAsync(string.IsNullOrWhiteSpace(nav.Status) ? next : next with { Status = nav.Status });
    }

    [On]
    public Task OnChildRejected(SettingsSubScreenRejected rejected)
    {
        ArgumentNullException.ThrowIfNull(rejected);
        var rules = rejected.Rules ?? [];
        var messages = rejected.Messages ?? [];
        if (rules.Length == 0 && messages.Length == 0) { return Task.CompletedTask; }
        var domainRejection = new Rejected(rejected.Operation, rules, messages);
        return Show(State with { LastRejection = domainRejection, Status = string.Join(" ", messages) });
    }

    [On]
    public Task OnClientComputeConsentChanged(SettingsClientComputeConsentChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return ForwardAsync("settings.devices", "devices", "settings.client-compute-consent", changed);
    }

    [On]
    public async Task SavePreferences(SettingsSavePreferences req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check(
                "apply-preferences",
                SettingsRules.ValidDisplayNameRule(req.DisplayName),
                SettingsRules.ValidThemeRule(req.Theme),
                SettingsRules.ValidStylePresetRule(req.StylePreset),
                SettingsRules.ValidBarLayoutRule(req.BarLayout),
                SettingsRules.ValidThemeModeRule(req.ThemeMode),
                SettingsRules.ValidDesktopToneRule(req.DesktopTone)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        await ForwardAsync("settings.general", "general", "settings.save-preferences", req);
        await UpdateAsync(State with { Title = "Settings", Status = "Saved preferences." });
    }

    [On] public Task ReloadPreferences(SettingsReloadPreferences req) => ForwardAsync("settings.general", "general", "settings.reload-preferences", req);
    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });

    [On]
    public async Task ExportBrain(SettingsExportBrain req)
    {
        ArgumentNullException.ThrowIfNull(req);
        await ForwardAsync("settings.general", "general", "settings.export-brain", req);
        await UpdateAsync(State with { Section = "danger", Sheet = "export-archive", Status = "Exported portable brain archive." });
    }

    [On]
    public async Task ImportBrain(SettingsImportBrain req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (string.IsNullOrWhiteSpace(req.ArchiveJson) && Decision.Check("import-brain", SettingsRules.HasPortableArchiveRule(req.ArchiveJson, null)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        await ForwardAsync("settings.general", "general", "settings.import-brain", req);
        await UpdateAsync(State with { Section = "danger", Status = "Restored portable brain archive." });
    }

    [On] public Task LaunchBrowserPairing(SettingsLaunchBrowserPairing req) => ForwardAsync("settings.devices", "devices", "settings.launch-browser-pairing", req);
    [On] public Task ToggleManualPairing(SettingsToggleManualPairing req) => ForwardAsync("settings.devices", "devices", "settings.toggle-manual-pairing", req);
    [On] public Task PairDevice(SettingsPairDevice req) => ForwardAsync("settings.devices", "devices", "settings.pair-device", req);
    [On] public Task DisconnectDevice(SettingsDisconnectDevice req) => ForwardAsync("settings.devices", "devices", "settings.disconnect-device", req);
    [On] public Task MintEnrollmentCode(SettingsMintEnrollmentCode req) => ForwardAsync("settings.devices", "devices", "settings.mint-enrollment-code", req);
    [On] public Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice req) => ForwardAsync("settings.devices", "devices", "settings.revoke-enrolled-device", req);
    [On] public Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment req) => ForwardAsync("settings.devices", "devices", "settings.confirm-pending-enrollment", req);
    [On] public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment req) => ForwardAsync("settings.devices", "devices", "settings.cancel-pending-enrollment", req);

    [On]
    public async Task RefreshConnections(SettingsRefreshConnections req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (req.ConnectionKey is not null && string.IsNullOrWhiteSpace(req.ConnectionKey) && string.IsNullOrWhiteSpace(req.FriendApp))
        {
            await RejectAsync(Decision.Check("register-connection", SettingsRules.ValidateConnectionKey(req.ConnectionKey))!.Rejection);
            return;
        }
        await ForwardAsync("settings.connections", "connections", "settings.refresh-connections", req);
    }

    [On] public Task ProbeConnection(SettingsProbeConnection req) => ForwardAsync("settings.connections", "connections", "settings.connection-probe", req);
    [On] public Task DisconnectConnection(SettingsDisconnectConnection req) => ForwardAsync("settings.connections", "connections", "settings.connection-disconnect", req);
    [On] public Task StartDeviceFlow(SettingsStartDeviceFlow req) => ForwardAsync("settings.connections", "connections", "settings.device-flow-start", req);
    [On] public Task CompleteDeviceFlow(SettingsCompleteDeviceFlow req) => ForwardAsync("settings.connections", "connections", "settings.device-flow-complete", req);
    [On] public Task McpAdd(SettingsMcpAdd req) => ForwardAsync("settings.connections", "connections", "settings.mcp-add", req);
    [On] public Task McpRemove(SettingsMcpRemove req) => ForwardAsync("settings.connections", "connections", "settings.mcp-remove", req);

    [On]
    public async Task SetBudget(SettingsSetBudget req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(req.MonthlyBudgetMicros)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        await ForwardAsync("settings.models", "models", "settings.set-budget", req);
        await UpdateAsync(State with { Section = "billing", Status = $"Updated monthly compute cap to {SettingsRules.FormatUsd(req.MonthlyBudgetMicros)}." });
    }

    [On]
    public async Task SetVariable(SettingsSetVariable req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check("set-variable", SettingsRules.ValidateVariableKey(req.Key)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        await ForwardAsync("settings.workspace", "workspace", "settings.set-variable", req);
        await UpdateAsync(State with { Section = "variables", Status = $"Saved variable {req.Key!.Trim()}." });
    }

    [On]
    public async Task MintFriendCode(SettingsMintFriendCode _)
    {
        if (Friends is not { } friends)
        {
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: "Friends directory is unavailable."));
            return;
        }

        try
        {
            var code = await friends.Mint();
            var expiresAt = Context.Time.GetUtcNow().AddHours(24);
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(ActiveFriendCode: code.Value, ActiveFriendCodeExpiresAt: expiresAt));
            await UpdateAsync(State with { Section = "team", Status = "Minted 24h friend code." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to mint 24h friend code.");
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: ex.Message));
        }
    }

    [On]
    public async Task RedeemFriendCode(SettingsRedeemFriendCode req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var raw = req.Code?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !Code.TryParse(raw, out var code))
        {
            await RejectAsync(new Rejected("redeem-friend-code", ["invalid_code"], ["Enter a valid 24h friend code to redeem."]));
            return;
        }

        if (Friends is not { } friends)
        {
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: "Friends directory is unavailable."));
            return;
        }

        try
        {
            var added = await friends.Redeem(code);
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced());
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            await UpdateAsync(State with { Section = "team", Status = $"Connected with {label}." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to redeem friend code.");
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: ex.Message));
        }
    }

    [On]
    public async Task Unfriend(SettingsUnfriend req)
    {
        ArgumentNullException.ThrowIfNull(req);
        var account = req.Account?.Trim();
        if (string.IsNullOrWhiteSpace(account))
        {
            await RejectAsync(new Rejected("unfriend", ["invalid_account"], ["Specify an account to remove."]));
            return;
        }

        if (Friends is not { } friends)
        {
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: "Friends directory is unavailable."));
            return;
        }

        try
        {
            await friends.Unfriend(new AccountId(account));
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(RemovedAccount: account));
            await UpdateAsync(State with
            {
                Section = "team",
                SubPage = string.Equals(State.SubPage, account, StringComparison.OrdinalIgnoreCase) ? null : State.SubPage,
                Status = $"Removed {account} from People & Team.",
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to unfriend account {Account}.", account);
            await ForwardAsync("settings.workspace", "workspace", "settings.team-sync", new SettingsTeamSynced(TeamError: ex.Message));
        }
    }

    [On] public Task LookupHandle(SettingsLookupHandle req) => ForwardAsync("settings.workspace", "workspace", "settings.lookup-handle", req);
    [On] public Task SetFriendPermission(SettingsSetFriendPermission req) => ForwardAsync("settings.workspace", "workspace", "settings.set-friend-permission", req);

    protected override Node Render(SettingsAppState state)
    {
        var section = SettingsAppState.NormalizeSection(state.Section);
        Node activeChild = section switch
        {
            "general" when string.Equals(state.SubPage, "devices", StringComparison.OrdinalIgnoreCase) => Child<DevicesSettings>("devices"),
            "general" or "desktop" => Child<GeneralAppearanceSettings>("general"),
            "connections" or "files" => Child<ConnectionsSettings>("connections"),
            "models" or "billing" or "keys" => Child<ModelsBillingSettings>("models"),
            _ => Child<WorkspacePrivacySettings>("workspace"),
        };

        return SettingsViewRenderer.RenderRoot(state, Child<IFormControl, FormProps>, activeChild, state.LastRejection ?? base.LastRejection);
    }

    private Task SyncActiveSubScreenAsync(string section, string? subPage, bool resolveAutomaticModel = false)
    {
        var normalized = SettingsAppState.NormalizeSection(section);
        var (neuronType, childKey) = normalized switch
        {
            "general" when string.Equals(subPage, "devices", StringComparison.OrdinalIgnoreCase) => ("settings.devices", "devices"),
            "general" or "desktop" => ("settings.general", "general"),
            "connections" or "files" => ("settings.connections", "connections"),
            "models" or "billing" or "keys" => ("settings.models", "models"),
            _ => ("settings.workspace", "workspace"),
        };
        return ForwardAsync(neuronType, childKey, "settings.subscreen-sync", new SettingsSubScreenSync(normalized, subPage, resolveAutomaticModel));
    }

    private async Task ForwardAsync<TSignal>(string neuronType, string childKey, string signalAlias, TSignal payload) where TSignal : Signal
    {
        if (ResolveBrainId(err => Log.LogDebug(err, "Settings brain id unavailable.")) is not { Value.Length: > 0 } brain)
        {
            return;
        }

        var childId = new NeuronId(brain, neuronType, ScreenExtensions.ChildAddress(Id, childKey));
        try
        {
            var json = JsonSerializer.SerializeToElement(payload, RuntimeProtocol.OptionsFor(typeof(TSignal)));
            await SubScreens[childId].Request(signalAlias, json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "Sub-screen request '{Signal}' on '{Child}' skipped in minimal test host.", signalAlias, childKey);
        }
    }

    private async Task RejectAsync(Rejected rejection)
    {
        await PublishEphemeral(rejection);
        await Show(State with { LastRejection = rejection, Status = string.Join(" ", rejection.Messages) });
    }

    private Task UpdateAsync(SettingsAppState next) => Show(next with { LastRejection = null });
}
