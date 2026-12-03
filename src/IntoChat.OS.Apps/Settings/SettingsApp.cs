/*
# Settings
Role: Shell
Shipped: true
Operations: open, read, refresh-connections, save-preferences, reload-preferences, reconcile-preferences, navigate, go-back, export-brain, import-brain, set-variable, set-budget, connection-probe, connection-disconnect, device-flow-start, device-flow-complete, mcp-add, mcp-remove, app-setting, mint-friend-code, redeem-friend-code, unfriend, lookup-handle, set-friend-permission

Thin declarative System Settings navigation shell for IntoChat OS (`Item #642` Wave 1A).
Composes bounded-context AggregateScreen sub-screens (`GeneralAppearanceSettings`, `DevicesSettings`,
`ConnectionsSettings`, `ModelsBillingSettings`, `WorkspacePrivacySettings`) wired directly via `IBrain`,
zero mutable grain fields, and pure UI navigation state (`SettingsAppState`).
*/
using DigitalBrain;
using DigitalBrain.Contracts;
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
[DigitalBrain.Access.OwnerSurface]
[Screen("app.settings", Title = "Settings", Icon = "settings", Category = "System", Dock = 5)]
public sealed class SettingsApp : AggregateScreen<SettingsAppState>, INavigatedTo<SettingsNavArgs>, INavigatedFrom
{
    public const string DefaultMunclyCrmUrl = SettingsRules.DefaultMunclyCrmUrl;
    public const string MunclyMcpServerName = SettingsRules.MunclyMcpServerName;
    public const string FriendGrantsVariable = SettingsRules.FriendGrantsVariable;

    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    private IFriends? Friends
    {
        get
        {
            var type = DefaultNeuronTypeAttribute.Of(typeof(IFriends));
            return type is not null && Context.ClassOf(type) is not null ? Brain.Get<IFriends>(FriendsDefaults.KeyPart) : null;
        }
    }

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
        new("danger", "Danger zone", "export archive zip delete account reset brain stop ino resume ino kill switch", "os://window/settings?section=danger", "triangle-alert", "Organization & System"),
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
            new("app-setting", "Change one setting on an app's page under Settings > Apps: a toggle's new value, or an action pressed."),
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
        await FollowSubScreen<GeneralAppearanceSettings>("general");
        await FollowSubScreen<DevicesSettings>("devices");
        await FollowSubScreen<ConnectionsSettings>("connections");
        await FollowSubScreen<ModelsBillingSettings>("models");
        await FollowSubScreen<WorkspacePrivacySettings>("workspace");
        await FollowChild<WorkspacePrivacySettings, SettingsRedeemFriendCode>("workspace");
        await FollowSubScreen<AppsSettings>("apps");
    }

    private async Task FollowSubScreen<TChild>(string key) where TChild : class
    {
        await FollowChild<TChild, SettingsSubScreenNavRequested>(key);
        await FollowChild<TChild, SettingsSubScreenOutcome>(key);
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
        // "apps/muncly" opens one app's page: a window's "App settings" lands there.
        var (requested, subPage) = SplitSectionPath(request.Section);
        var section = string.IsNullOrWhiteSpace(requested) ? State.Section : NormalizeSection(requested);
        var next = State with { Section = section, SubPage = subPage, Sheet = null, Title = "Settings", Status = "Settings" };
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

    // The nav search filters as the person types.
    [On]
    public Task Filter(SettingsFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return UpdateAsync(State.Filter(filter.Value?.Trim() ?? ""));
    }

    [On]
    public async Task OnSubScreenNav(SettingsSubScreenNavRequested nav)
    {
        ArgumentNullException.ThrowIfNull(nav);
        var next = nav.GoBack ? State.GoBack() : State.Navigate(nav.Section, nav.SubPage, nav.Sheet);
        await SyncActiveSubScreenAsync(next.Section, next.SubPage);
        await UpdateAsync(string.IsNullOrWhiteSpace(nav.Status) ? next : next with { Status = nav.Status });
    }

    // A sub-screen's action ended: a rejection becomes the banner and the Rejected an operation caller reads; anything else is the status.
    [On]
    public async Task OnSubScreenOutcome(SettingsSubScreenOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (outcome.Rules is { Length: > 0 } || outcome.Messages is { Length: > 0 })
        {
            await RejectAsync(new Rejected(outcome.Operation ?? "", outcome.Rules ?? [], outcome.Messages ?? []));
            return;
        }

        var section = string.IsNullOrWhiteSpace(outcome.Section) ? State.Section : NormalizeSection(outcome.Section);
        var moved = !string.Equals(section, State.Section, StringComparison.Ordinal)
            || (outcome.SubPage is not null && !string.Equals(outcome.SubPage, State.SubPage, StringComparison.Ordinal));
        var next = State with
        {
            Section = section,
            SubPage = outcome.SubPage ?? (moved ? null : State.SubPage),
            Sheet = outcome.Sheet ?? (moved ? null : State.Sheet),
            Status = string.IsNullOrWhiteSpace(outcome.Status) ? State.Status : outcome.Status,
        };
        if (moved) { await SyncActiveSubScreenAsync(next.Section, next.SubPage); }
        await UpdateAsync(next);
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

        await ForwardAsync("general", req);
    }

    [On] public Task ReloadPreferences(SettingsReloadPreferences req) => ForwardAsync("general", req);
    [On] public Task ReconcilePreferences(SettingsReconcilePreferences _) => UpdateAsync(State with { Title = "Settings", Status = "Settings" });

    // The archive lives with the General sub-screen, which draws the Danger zone; a restore without JSON uses the last export there.
    [On] public Task ExportBrain(SettingsExportBrain req) => ForwardAsync("general", req);
    [On] public Task ImportBrain(SettingsImportBrain req) => ForwardAsync("general", req);

    // Stop and Resume Ino live in the Danger zone too; the General sub-screen writes the posture as the person, through its own proxy.
    [On] public Task StopIno(SettingsStopIno req) => ForwardAsync("general", req);
    [On] public Task DismissStopIno(SettingsDismissStopIno req) => ForwardAsync("general", req);
    [On] public Task ResumeIno(SettingsResumeIno req) => ForwardAsync("general", req);

    [On] public Task LaunchBrowserPairing(SettingsLaunchBrowserPairing req) => ForwardAsync("devices", req);
    [On] public Task ToggleManualPairing(SettingsToggleManualPairing req) => ForwardAsync("devices", req);
    [On] public Task PairDevice(SettingsPairDevice req) => ForwardAsync("devices", req);
    [On] public Task DisconnectDevice(SettingsDisconnectDevice req) => ForwardAsync("devices", req);
    [On] public Task MintEnrollmentCode(SettingsMintEnrollmentCode req) => ForwardAsync("devices", req);
    [On] public Task RevokeEnrolledDevice(SettingsRevokeEnrolledDevice req) => ForwardAsync("devices", req);
    [On] public Task ConfirmPendingEnrollment(SettingsConfirmPendingEnrollment req) => ForwardAsync("devices", req);
    [On] public Task CancelPendingEnrollment(SettingsCancelPendingEnrollment req) => ForwardAsync("devices", req);

    [On]
    public async Task RefreshConnections(SettingsRefreshConnections req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (req.ConnectionKey is not null && string.IsNullOrWhiteSpace(req.ConnectionKey) && string.IsNullOrWhiteSpace(req.FriendApp))
        {
            await RejectAsync(Decision.Check("register-connection", SettingsRules.ValidateConnectionKey(req.ConnectionKey))!.Rejection);
            return;
        }
        await ForwardAsync("connections", req);
    }

    [On] public Task ProbeConnection(SettingsProbeConnection req) => ForwardAsync("connections", req);
    [On] public Task DisconnectConnection(SettingsDisconnectConnection req) => ForwardAsync("connections", req);
    [On] public Task StartDeviceFlow(SettingsStartDeviceFlow req) => ForwardAsync("connections", req);
    [On] public Task CompleteDeviceFlow(SettingsCompleteDeviceFlow req) => ForwardAsync("connections", req);
    [On] public Task McpAdd(SettingsMcpAdd req) => ForwardAsync("connections", req);
    [On] public Task McpRemove(SettingsMcpRemove req) => ForwardAsync("connections", req);

    [On]
    public async Task SetBudget(SettingsSetBudget req)
    {
        ArgumentNullException.ThrowIfNull(req);
        if (Decision.Check("set-budget", SettingsRules.ValidateBudget(req.MonthlyBudgetMicros)) is { } refused)
        {
            await RejectAsync(refused.Rejection);
            return;
        }

        await ForwardAsync("models", req);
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

        await ForwardAsync("workspace", req);
    }

    // The friends directory takes a person's acts only through app.settings (PersonActs), so Settings alone mints, redeems and
    // unfriends; the Workspace sub-screen draws People & Team and redraws from SettingsTeamSynced.
    [On]
    public async Task MintFriendCode(SettingsMintFriendCode _)
    {
        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }

        try
        {
            var code = await friends.Mint();
            var expiresAt = Context.Time.GetUtcNow().AddHours(24);
            await ForwardAsync("workspace", new SettingsTeamSynced(ActiveFriendCode: code.Value, ActiveFriendCodeExpiresAt: expiresAt));
            await UpdateAsync(State with { Section = "team", Status = "Minted 24h friend code." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to mint 24h friend code.");
            await TeamFailedAsync(ex.Message);
        }
    }

    // The operation, and the Workspace sub-screen's redeem form, which hands its code here.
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

        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }

        try
        {
            var added = await friends.Redeem(code);
            await ForwardAsync("workspace", new SettingsTeamSynced());
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            await UpdateAsync(State with { Section = "team", Status = $"Connected with {label}." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to redeem friend code.");
            await TeamFailedAsync(ex.Message);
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

        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }

        try
        {
            await friends.Unfriend(new AccountId(account));
            await ForwardAsync("workspace", new SettingsTeamSynced(RemovedAccount: account));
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
            await TeamFailedAsync(ex.Message);
        }
    }

    // A friends-directory failure is shown on People & Team and in the status line; it never reads as success.
    private async Task TeamFailedAsync(string error)
    {
        await ForwardAsync("workspace", new SettingsTeamSynced(TeamError: error));
        await UpdateAsync(State with { Section = "team", Status = error });
    }

    [On] public Task ApplyAppSetting(SettingsAppSettingApply req) => ForwardAsync("apps", req);
    [On] public Task MemorySearch(SettingsMemorySearch req) => ForwardAsync("apps", req);
    [On] public Task MemorySetScope(SettingsMemorySetScope req) => ForwardAsync("apps", req);
    [On] public Task MemoryBeginEdit(SettingsMemoryBeginEdit req) => ForwardAsync("apps", req);
    [On] public Task MemoryCancelEdit(SettingsMemoryCancelEdit req) => ForwardAsync("apps", req);
    [On] public Task MemorySaveRule(SettingsMemorySaveRule req) => ForwardAsync("apps", req);
    [On] public Task MemorySaveFact(SettingsMemorySaveFact req) => ForwardAsync("apps", req);
    [On] public Task MemoryDelete(SettingsMemoryDelete req) => ForwardAsync("apps", req);
    [On] public Task MemoryUndoDelete(SettingsMemoryUndoDelete req) => ForwardAsync("apps", req);
    [On] public Task MemoryExport(SettingsMemoryExport req) => ForwardAsync("apps", req);
    [On] public Task MemoryClearExport(SettingsMemoryClearExport req) => ForwardAsync("apps", req);
    [On] public Task MemoryClearInput(SettingsMemoryClearInput req) => ForwardAsync("apps", req);
    [On] public Task MemoryBulkClear(SettingsMemoryBulkClear req) => ForwardAsync("apps", req);

    [On] public Task LookupHandle(SettingsLookupHandle req) => ForwardAsync("workspace", req);
    [On] public Task SetFriendPermission(SettingsSetFriendPermission req) => ForwardAsync("workspace", req);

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
                if (Decision.Check("install-link", SettingsRules.InstallLinkUrlRule(link)) is { } refusedLink)
                {
                    await RejectAsync(refusedLink.Rejection);
                    return;
                }

                await UserSettings.SetVariable("apps.last-install-link", link);
                await UpdateAsync(State with { Sheet = null, Status = $"Inspecting Smart App manifest from {link}." });
                return;

            case "add-connection":
            case "google-drive":
            case "google_drive":
                var connectorId = Val("connectorId");
                if (string.IsNullOrWhiteSpace(connectorId))
                {
                    connectorId = sheet is "google-drive" or "google_drive" ? "google-drive" : "";
                }

                if (Decision.Check("add-connection", SettingsRules.ValidateConnectionKey(connectorId)) is { } refusedConn)
                {
                    await RejectAsync(refusedConn.Rejection);
                    return;
                }

                var connectionId = SettingsRules.NormalizeConnectionSlug(Val("connectionId"), fallback: "main");
                await ForwardAsync("connections", new SettingsRefreshConnections($"{connectorId}/{connectionId}"));
                await UpdateAsync(State with { Sheet = null, Status = $"Registered connection '{connectorId}/{connectionId}'." });
                return;

            case "ollama-config":
                var endpoint = Val("endpoint");
                if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
                {
                    await RejectAsync(new Rejected("ollama-config", ["invalid_endpoint"], ["Local server endpoint must be an absolute http or https URL."]));
                    return;
                }

                await UserSettings.SetVariable("OLLAMA_HOST", endpoint);
                var effort = SettingsControls.TryNormalizeReasoningEffort(Val("reasoningEffort"));
                if (effort is not null)
                {
                    await UserSettings.SetVariable(SettingsControls.ReasoningEffortVariable, effort);
                }

                await SyncActiveSubScreenAsync(State.Section, State.SubPage);
                await UpdateAsync(State with { Sheet = null, Status = $"Saved local model endpoint {endpoint}." });
                return;

            case "invite":
                var handle = Val("handle");
                if (string.IsNullOrWhiteSpace(handle))
                {
                    await RejectAsync(new Rejected("invite-teammate", ["handle_required"], ["Enter a teammate @handle to invite."]));
                    return;
                }

                var role = Val("role");
                if (!string.IsNullOrWhiteSpace(role))
                {
                    await UserSettings.SetVariable("team.last-invite-role", role);
                }

                await ForwardAsync("workspace", new SettingsLookupHandle(handle));
                await UpdateAsync(State with { Sheet = null, Status = $"Looked up {handle} for invite." });
                return;

            case "export-archive":
                var archiveJson = Val("archiveJson");
                if (string.IsNullOrWhiteSpace(archiveJson))
                {
                    await ForwardAsync("general", new SettingsExportBrain());
                }
                else
                {
                    await ForwardAsync("general", new SettingsImportBrain(archiveJson));
                }

                await UpdateAsync(State with { Sheet = null });
                return;

            case "confirm-delete":
                var confirmation = Val("confirmation");
                if (Decision.Check("confirm-delete", SettingsRules.SheetResetConfirmationRule(confirmation)) is { } refusedReset)
                {
                    await RejectAsync(refusedReset.Rejection);
                    return;
                }

                try
                {
                    await ForwardAsync("general", new SettingsStopIno(CancelFlows: true, Confirmed: true));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.LogDebug(ex, "Security posture stop optional during brain reset confirmation.");
                }

                await UpdateAsync(State with { Sheet = null, Status = "Brain reset confirmed." });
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
        var activeChild = SubScreenOf(state.Section, state.SubPage) switch
        {
            "devices" => Child<DevicesSettings>("devices"),
            "general" => Child<GeneralAppearanceSettings>("general"),
            "connections" => Child<ConnectionsSettings>("connections"),
            "models" => Child<ModelsBillingSettings>("models"),
            "apps" => Child<AppsSettings>("apps"),
            _ => Child<WorkspacePrivacySettings>("workspace"),
        };

        return SettingsViewRenderer.RenderRoot(
            state,
            activeChild,
            state.LastRejection ?? base.LastRejection,
            Child<IFormControl, FormProps>);
    }

    // The child key of the sub-screen that draws a section; its neuron type is "settings.<key>".
    private static string SubScreenOf(string section, string? subPage) => SettingsAppState.NormalizeSection(section) switch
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

    private async Task SyncActiveSubScreenAsync(string section, string? subPage, bool resolveAutomaticModel = false)
    {
        var normalized = SettingsAppState.NormalizeSection(section);
        var childKey = SubScreenOf(normalized, subPage);
        // The brain admin's SETTINGS_MANAGED list locks controls; a sub-screen without the settings slot learns it here.
        var user = await UserSettings.Read();
        var managed = SettingsRules.ManagedControls(user.Variables);
        await ForwardAsync(childKey, new SettingsSubScreenSync(normalized, subPage, resolveAutomaticModel, managed));
    }

    // Awaited Dispatch, not one-way Request: a sub-screen's failure reaches this handler and its caller instead of a false success.
    private Task ForwardAsync<TSignal>(string childKey, TSignal payload) where TSignal : Signal
    {
        var brain = ResolveBrainId(err => Log.LogWarning(err, "Settings brain id unavailable."))
            ?? throw new InvalidOperationException($"Settings cannot reach its '{childKey}' sub-screen without a brain.");
        var childId = new NeuronId(brain, $"settings.{childKey}", ScreenExtensions.ChildAddress(Id, childKey));
        return Brain.Get<IScreen>(childId).Dispatch(Sends(payload));
    }

    private async Task RejectAsync(Rejected rejection)
    {
        await PublishEphemeral(rejection);
        await Show(State with { LastRejection = rejection, Status = string.Join(" ", rejection.Messages) });
    }

    private Task UpdateAsync(SettingsAppState next) => Show(next with { LastRejection = null });
}
