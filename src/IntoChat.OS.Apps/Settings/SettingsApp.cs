/*
# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, app-setting, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Declarative System Settings shell for IntoChat OS.
Owns navigation state (`SettingsAppState`) and six bounded section state slices (`General`, `Devices`,
`Connections`, `Models`, `Workspace`, `Apps`) rendered inline in one atomic `PublishedView` with zero
mutable grain fields and lazy per-section hydration.
*/
using System.Globalization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Identity.Local.Machine;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

[Neuron("app.settings")]
[DigitalBrain.Access.OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed partial class SettingsApp : AggregateScreen<SettingsAppState>, INavigatedTo<SettingsNavArgs>, INavigatedFrom
{
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;
    public const string AppName = ShippedApps.Settings;

    private IServiceProvider? Services { get; }

    public SettingsApp() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public SettingsApp(IServiceProvider? services = null) => Services = services;

    private T? Service<T>() where T : class => Services?.GetService<T>();

    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");

    private T? OptionalNeuron<T>(string key) where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;

    private T? OptionalSingleton<T>() where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>() : null;

    private BrainId? TryBrainOrNull() => ResolveBrainId(err => Log.LogDebug(err, "Brain id unavailable in SettingsApp."));

    private async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
    }

    private async Task TrySetToggleVariableAsync(string key, bool isOn)
    {
        try { await UserSettings.SetVariable($"settings.toggle.{key}", isOn ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping toggle {Key} persistence.", key); }
    }

    public static IReadOnlyList<SettingsSearchEntry> SearchIndex { get; } =
    [
        new("general", "General", "appearance theme dark light auto glass acrylic spatial cyber synaptic warm paper midnight nordic language timezone date format", "os://window/profile", "sliders-horizontal", "Preferences"),
        new("desktop", "Desktop & Dock", "dock pinned apps bar widgets notifications tokens clock background tone cream sand peat ink", "os://window/settings?section=desktop", "monitor", "Preferences"),
        new("apps", "Apps", "installed apps store link install permissions capabilities memory ino", "os://sheet/install", "layout-grid", "Capabilities & Data"),
        new("connections", "Connections", "postgres salesforce google drive github slack integrations webhook oauth reconnect", "os://window/settings?section=connections", "plug", "Capabilities & Data"),
        new("files", "Files", "storage drive local computer root desktop mode synced folders conflict naming", "os://sheet/conflict", "folder", "Capabilities & Data"),
        new("models", "AI", "ai models roles chat think fast hear speak talk embed image providers ollama foundry lm studio claude gpt gemini openai anthropic google xai openrouter local inference reasoning effort voice persona default model web search searxng brave tavily mcp servers microsoft learn tools connected client compute code sandbox icodesandbox device toggle", "os://window/settings?section=models", "sparkles", "Capabilities & Data"),
        new("keys", "Vault & API keys", "personal api key secrets token encryption vault 1password vaultwarden anthropic openai openrouter xai grok groq mistral google brave tavily", "os://window/secure", "key-round", "Capabilities & Data"),
        new("variables", "Variables and secrets", "environment variables key value table sealed secret vault scope local brain system", "os://window/settings?section=variables", "braces", "Capabilities & Data"),
        new("billing", "Billing & Usage", "usage tokens consumption credits balance auto top-up monthly spend limit payment invoices compute", "os://window/settings?section=billing", "credit-card", "Organization & System"),
        new("team", "Team and permissions", "teammates roster owner member guest invite person capability grants lfp circles", "os://window/settings?section=team", "users", "Organization & System"),
        new("notifications", "Notifications", "alerts approvals failed jobs mentions quiet hours schedule", "os://window/settings?section=notifications", "bell", "Organization & System"),
        new("keyboard", "Keyboard", "shortcuts hotkeys desktop conversation editor command palette", "os://window/settings?section=keyboard", "keyboard", "Organization & System"),
        new("danger", "Danger zone", "export archive zip delete account reset brain stop ino resume ino kill switch", "os://window/settings?section=danger", "triangle-alert", "Organization & System"),
    ];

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
            new("app-setting", "Change one setting on an app's page under Settings > Apps: a toggle's new value, or an action pressed."),
        ]);

    public static string NormalizeSection(string? section) => SettingsAppState.NormalizeSection(section);
    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query) => SettingsAppState.FilterSections(query);

    protected override string Title => State.Title;
    public new SettingsAppState State => base.State;
    public new Rejected? LastRejection => State.LastRejection ?? base.LastRejection;
    public View Render() => PreviewView(State);

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        foreach (var key in SettingsControls.DesktopToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ThemeMode);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.BarLayout);
        await FollowChild<IFormControl, Submitted>(SettingsControls.Regional);
        await FollowChild<ICheckBoxControl, Toggled>(SettingsWorkspaceAndSystemView.CancelInoFlowsKey);

        await FollowChild<IFormControl, Submitted>(SettingsControls.GitHubPat);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MunclyConnect);
        await FollowChild<IFormControl, Submitted>(SettingsControls.McpAddForm);
        await FollowChild<IToggleSwitchControl, Toggled>(SettingsControls.WebhooksTunnel);

        foreach (var role in Enum.GetValues<ModelRole>()) { await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.RoleKey(role)); }
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.WebSearchProvider);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.ReasoningEffort);
        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.VoicePersona);
        await FollowChild<IFormControl, Submitted>(SettingsControls.InstallModel);
        await FollowChild<IFormControl, Submitted>(SettingsControls.SearxngUrl);
        await FollowChild<IFormControl, Submitted>(SettingsControls.ApiKeys);
        foreach (var provider in ProviderCredentialCatalog.All) { await FollowChild<IFormControl, Submitted>(SettingsControls.ProviderKeyFormKey(provider.Id)); }
        if (Service<MachineId>() is { Value.Length: > 0 } machine)
        {
            try { await Follow<IDevice, InstallChanged>($"devices/{machine.Value}"); }
            catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping IDevice InstallChanged follow."); }
        }

        foreach (var key in SettingsControls.NotificationToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
        await FollowChild<IFormControl, Submitted>(SettingsControls.FriendHandle);
        await FollowChild<IFormControl, Submitted>(SettingsControls.FriendRedeem);

        await FollowChild<IComboBoxControl, SelectionChanged>(SettingsControls.MemoryScope);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryAddRuleForm);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryAddFactForm);
        await FollowChild<IFormControl, Submitted>(SettingsControls.MemoryEditItemForm);
    }

    public async Task OnNavigatedTo(NavigationArrival<SettingsNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        var transition = ViewTransition.Normalize(arrival.Transition);
        ActiveTransition = transition;
        await UpdateAsync(await SyncActiveSectionAsync(State.ApplyArrival(arrival.Args, transition)));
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
        var (requested, subPage) = SplitSectionPath(request.Section);
        var section = string.IsNullOrWhiteSpace(requested) ? State.Section : NormalizeSection(requested);
        var next = State with { Section = section, SubPage = subPage, Sheet = null, Title = "Settings", Status = "Settings" };
        await UpdateAsync(await SyncActiveSectionAsync(next, resolveAutomaticModel: true));
    }

    [On]
    public async Task Read(SettingsRead request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await UpdateAsync(await SyncActiveSectionAsync(State));
    }

    [On]
    public async Task Navigate(SettingsNavigate request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await UpdateAsync(await SyncActiveSectionAsync(State.Navigate(request.Section, request.SubPage, request.Sheet, request.SearchQuery)));
    }

    [On]
    public async Task GoBack(SettingsGoBack request)
    {
        ArgumentNullException.ThrowIfNull(request);
        await UpdateAsync(await SyncActiveSectionAsync(State.GoBack()));
    }

    [On]
    public Task ClearSearch(SettingsClearSearch request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return UpdateAsync(State.Filter(""));
    }

    [On]
    public Task Filter(SettingsFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return UpdateAsync(State.Filter(filter.Value?.Trim() ?? ""));
    }

    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });

    [On]
    public Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild ?? string.Empty;
        if (string.Equals(key, SettingsWorkspaceAndSystemView.CancelInoFlowsKey, StringComparison.Ordinal)
            || SettingsControls.DesktopToggleKeys.Contains(key, StringComparer.Ordinal))
        {
            return HandleGeneralToggledAsync(key, toggled.IsOn);
        }
        if (string.Equals(key, SettingsControls.WebhooksTunnel, StringComparison.Ordinal)) { return HandleWebhooksTunnelToggledAsync(toggled.IsOn); }
        if (SettingsControls.NotificationToggleKeys.Contains(key, StringComparer.Ordinal)) { return HandleWorkspaceToggledAsync(key, toggled.IsOn); }
        return key.StartsWith(TogglePrefix, StringComparison.Ordinal) ? HandleAppSettingToggledAsync(key, toggled.IsOn) : Task.CompletedTask;
    }

    [On]
    public Task OnSelectionChanged(SelectionChanged changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        var key = SignalChild;
        if (key is SettingsControls.ThemeMode or SettingsControls.BarLayout) { return HandleGeneralSelectionChangedAsync(key, changed.Id); }
        return string.Equals(key, SettingsControls.MemoryScope, StringComparison.Ordinal)
            ? MemorySetScope(new SettingsMemorySetScope(changed.Id))
            : HandleModelsSelectionChangedAsync(key, changed.Id);
    }

    [On]
    public Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        string? ValOrNull(string field) => submitted.Values.TryGetValue(field, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;
        string Val(string field) => submitted.Values.TryGetValue(field, out var v) ? v?.Trim() ?? "" : "";
        int IntVal(string field, int fallback)
            => int.TryParse(Val(field), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? Math.Clamp(parsed, 1, 10) : fallback;

        var form = SignalChild;
        return form switch
        {
            SettingsControls.Regional => SavePreferences(new SettingsSavePreferences(
                DisplayName: ValOrNull("displayName"), Language: ValOrNull("language"), TimeZone: ValOrNull("timeZone"), DateFormat: ValOrNull("dateFormat"))),
            SettingsControls.GitHubPat or SettingsControls.MunclyConnect or SettingsControls.McpAddForm => HandleConnectionsSubmittedAsync(form, submitted),
            SettingsControls.InstallModel => InstallModelAsync(ValOrNull("model")),
            SettingsControls.SearxngUrl => SetSearxngUrlAsync(Val("url")),
            SettingsControls.ApiKeys => SealApiKeysAsync(submitted.SecretRefs),
            SettingsControls.FriendHandle => LookupHandle(new SettingsLookupHandle(Val("handle"))),
            SettingsControls.FriendRedeem => RedeemFriendCode(new SettingsRedeemFriendCode(Val("code"))),
            SettingsControls.MemoryAddRuleForm or SettingsControls.MemoryAddFactForm or SettingsControls.MemoryEditItemForm => HandleMemorySubmittedAsync(form, Val, IntVal),
            _ when SettingsControls.IsProviderKeyFormKey(form) => SealApiKeysAsync(submitted.SecretRefs),
            _ => Task.CompletedTask,
        };
    }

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

        await UserSettings.SetVariable("files.conflict-policy", policy);
        await UpdateAsync(State with { Sheet = null, Status = $"Saved file conflict policy: {policy}." });
    }

    [On]
    public async Task OnSubmitSheet(SettingsSubmitSheet request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var sheet = string.IsNullOrWhiteSpace(request.Sheet) ? (State.Sheet ?? "") : request.Sheet.Trim();
        var values = request.Values;
        string Val(string key) => values is not null && values.TryGetValue(key, out var v) ? v?.Trim() ?? "" : "";

        switch (sheet)
        {
            case "install-link":
                var link = Val("link");
                if (Decision.Check("install-link", SettingsRules.InstallLinkUrlRule(link)) is { } refusedLink) { await RejectAsync(refusedLink.Rejection); return; }
                await UserSettings.SetVariable("apps.last-install-link", link);
                await UpdateAsync(State with { Sheet = null, Status = $"Inspecting Smart App manifest from {link}." });
                return;

            case "add-connection":
            case "google-drive":
            case "google_drive":
                var connectorId = Val("connectorId");
                if (string.IsNullOrWhiteSpace(connectorId)) { connectorId = sheet is "google-drive" or "google_drive" ? "google-drive" : ""; }
                if (Decision.Check("add-connection", SettingsRules.ValidateConnectionKey(connectorId)) is { } refusedConn) { await RejectAsync(refusedConn.Rejection); return; }
                var connectionId = SettingsRules.NormalizeConnectionSlug(Val("connectionId"), fallback: "main");
                var (connState, _) = await RefreshConnectionsCoreAsync(new SettingsRefreshConnections($"{connectorId}/{connectionId}"));
                await UpdateAsync(connState with { Sheet = null, Status = $"Registered connection '{connectorId}/{connectionId}'." });
                return;

            case "ollama-config":
                var endpoint = Val("endpoint");
                if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                {
                    await RejectAsync(new Rejected("ollama-config", ["invalid_endpoint"], ["Local server endpoint must be an absolute http or https URL."]));
                    return;
                }
                await UserSettings.SetVariable("OLLAMA_HOST", endpoint);
                if (SettingsControls.TryNormalizeReasoningEffort(Val("reasoningEffort")) is { } effort) { await UserSettings.SetVariable(SettingsControls.ReasoningEffortVariable, effort); }
                await UpdateAsync((await SyncActiveSectionAsync(State)) with { Sheet = null, Status = $"Saved local model endpoint {endpoint}." });
                return;

            case "invite":
                var handle = Val("handle");
                if (string.IsNullOrWhiteSpace(handle)) { await RejectAsync(new Rejected("invite-teammate", ["handle_required"], ["Enter a teammate @handle to invite."])); return; }
                var role = Val("role");
                if (!string.IsNullOrWhiteSpace(role)) { await UserSettings.SetVariable("team.last-invite-role", role); }
                var (teamState, _) = await LookupHandleCoreAsync(new SettingsLookupHandle(handle));
                await UpdateAsync(teamState with { Section = "team", Sheet = null, Status = $"Looked up {handle} for invite." });
                return;

            case "export-archive":
                var archiveJson = Val("archiveJson");
                if (string.IsNullOrWhiteSpace(archiveJson))
                {
                    var (exportedState, exportResult) = await ExportBrainCoreAsync();
                    await UpdateAsync(exportedState with { Section = "danger", Sheet = null, Status = exportResult.Status });
                    return;
                }
                var (importedState, importResult) = await ImportBrainCoreAsync(new SettingsImportBrain(archiveJson));
                if (importResult.Rejection is { } rejectedImport) { await RejectAsync(importedState, rejectedImport); return; }
                await UpdateAsync(importedState with { Section = "danger", Sheet = null, Status = importResult.Status });
                return;

            case "confirm-delete":
                if (Decision.Check("confirm-delete", SettingsRules.SheetResetConfirmationRule(Val("confirmation"))) is { } refusedReset) { await RejectAsync(refusedReset.Rejection); return; }
                var afterStop = State;
                try { (afterStop, _) = await StopInoCoreAsync(new SettingsStopIno(CancelFlows: true, Confirmed: true)); }
                catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Security posture stop optional during brain reset confirmation."); }
                await UpdateAsync(afterStop with { Sheet = null, Status = "Brain reset confirmed." });
                return;

            case "conflict":
                await OnSetConflictPolicy(new SettingsSetConflictPolicy(Val("policy")));
                return;

            default:
                var value = Val("value");
                if (!string.IsNullOrWhiteSpace(sheet) && !string.IsNullOrWhiteSpace(value))
                {
                    await UserSettings.SetVariable($"settings.sheet.{SettingsControls.SheetFormKey(sheet)}", value);
                }
                await UpdateAsync(State with { Sheet = null, Status = $"Applied {sheet} configuration." });
                return;
        }
    }

    protected override Node Render(SettingsAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = SettingsAppState.NormalizeSection(state.Section);
        var activeSlice = SubScreenOf(normalized, state.SubPage) switch
        {
            "devices" => SettingsGeneralAndDevicesView.RenderDevicesSection(state.Devices, ChildBuilders),
            "general" => RenderGeneralSlice(state.General with { Section = normalized }),
            "connections" => RenderConnectionsSlice(state.Connections with { Section = normalized, SubPage = state.SubPage }),
            "models" => RenderModelsSlice(state.Models with { Section = normalized, SubPage = state.SubPage }),
            "apps" => AppsSettingsView.Render(state.Apps with { Section = "apps", SubPage = state.SubPage }, ChildBuilders),
            _ => RenderWorkspaceSlice(state.Workspace with { Section = normalized, SubPage = state.SubPage }),
        };

        return SettingsViewRenderer.RenderRoot(state, activeSlice, state.LastRejection ?? base.LastRejection, Child<IFormControl, FormProps>);
    }

    internal static string SubScreenOf(string section, string? subPage) => SettingsAppState.NormalizeSection(section) switch
    {
        "general" when string.Equals(subPage, "devices", StringComparison.OrdinalIgnoreCase) => "devices",
        "general" or "desktop" or "danger" => "general",
        "connections" or "files" => "connections",
        "models" or "billing" or "keys" => "models",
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
        var normalized = SettingsAppState.NormalizeSection(next.Section);
        var target = SubScreenOf(normalized, next.SubPage);
        if (target == "apps") { return await HydrateAppsSliceAsync(next, next.SubPage); }

        var user = await TryReadUserSettingsAsync();
        var managed = SettingsRules.ManagedControls(user?.Variables);
        return target switch
        {
            "devices" => next with { Devices = await HydrateDevicesSliceAsync(next.Devices, user) },
            "general" => next with { General = await HydrateGeneralSliceAsync(next.General, normalized, user) },
            "connections" => next with { Connections = await HydrateConnectionsSliceAsync(next.Connections, normalized, next.SubPage, managed) },
            "models" => next with { Models = await HydrateModelsSliceAsync(next.Models, normalized, next.SubPage, user, resolveAutomaticModel) },
            _ => next with { Workspace = await HydrateWorkspaceSliceAsync(next.Workspace, normalized, next.SubPage, user) },
        };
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
