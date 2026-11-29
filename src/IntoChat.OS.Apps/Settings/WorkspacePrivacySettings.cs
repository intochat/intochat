using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public sealed record WorkspacePrivacySettingsState(
    string Section = "apps",
    string? SubPage = null,
    string DisplayName = "User",
    string DefaultModel = "",
    string StylePreset = "fluent-acrylic",
    string TimeZone = "UTC",
    IReadOnlyList<UserVariableEntry>? Variables = null,
    IReadOnlyList<string>? DeployedUnits = null,
    IReadOnlyList<Approval>? PendingApprovals = null,
    Friend[]? TeamRoster = null,
    string? ActiveFriendCode = null,
    DateTimeOffset? ActiveFriendCodeExpiresAt = null,
    string? HandleLookupResult = null,
    string? TeamError = null,
    string[]? FriendConnectionGrants = null,
    bool NotifyApprovals = true,
    bool NotifyBackgroundJobs = true,
    bool NotifyConnectionHealth = true,
    bool QuietHoursEnabled = false)
{
    public WorkspacePrivacySettingsState()
        : this(DefaultModel: "")
    {
    }

    // An unset model is the catalog's device chat default; the literal lives only in models.json.
    public string DefaultModel { get; init; } = string.IsNullOrEmpty(DefaultModel) ? KnownModels.Defaults.Device[ModelRole.Chat].Value : DefaultModel;

    [Invariant("Stored configuration variables carry non-empty keys."), JsonIgnore]
    public bool ValidVariablesInvariant => (Variables ?? []).All(static v => !string.IsNullOrWhiteSpace(v.Key));
}

/// <summary>
/// Bounded-context Settings sub-screen for Apps, Variables &amp; Secrets, People &amp; Team,
/// Notifications &amp; Approvals, Keyboard shortcuts, and Danger Zone.
/// </summary>
[Neuron("settings.workspace")]
public sealed partial class WorkspacePrivacySettings : AggregateScreen<WorkspacePrivacySettingsState>
{
    [Slot(Key = "settings")] private partial IUserSettings UserSettings { get; }
    [Slot(Key = "ino/synapses", Required = false)] private partial ISynapseStudio? SynapseStudio { get; }
    [Slot(Key = "approvals/index", Required = false)] private partial IApprovals? Approvals { get; }
    [Slot(Key = FriendsDefaults.KeyPart, Required = false)] private partial IFriends? Friends { get; }
    [Slot(Required = false)] private partial SlotCollection<IHandleDirectory> Handles { get; }

    public WorkspacePrivacySettings() { }

    protected override string Title => "Workspace & Privacy";

    private ILogger Log => GetLogger();

    private SettingsChildren ChildBuilders => new(
        Child<IToggleSwitchControl, ToggleSwitchProps>,
        Child<IComboBoxControl, ComboBoxProps>,
        Child<IFormControl, FormProps>);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        foreach (var key in SettingsControls.NotificationToggleKeys) { await FollowChild<IToggleSwitchControl, Toggled>(key); }
        await FollowChild<IFormControl, Submitted>(SettingsControls.FriendHandle);
        await FollowChild<IFormControl, Submitted>(SettingsControls.FriendRedeem);
    }

    // Chat's "+ Add Friend" lands on People & Team: the @handle and friend-code forms submit here.
    [On]
    public async Task OnSubmitted(Submitted submitted)
    {
        ArgumentNullException.ThrowIfNull(submitted);
        string Val(string field) => submitted.Values.TryGetValue(field, out var v) ? v?.Trim() ?? "" : "";
        var result = SignalChild switch
        {
            SettingsControls.FriendHandle => await LookupHandle(new SettingsLookupHandle(Val("handle"))),
            SettingsControls.FriendRedeem => await RedeemFriendCode(new SettingsRedeemFriendCode(Val("code"))),
            _ => null,
        };
        if (result is null) { return; }
        if (result.Rejection is { } rejection)
        {
            await Publish(new SettingsSubScreenRejected(rejection.Operation, rejection.Rules, rejection.Messages));
            return;
        }
        await Publish(new SettingsSubScreenNavRequested(result.NavigateSection ?? "team", State.SubPage, Status: result.Status));
    }

    public Task<WorkspacePrivacySettingsState> ReadState() => Task.FromResult(State);

    public async Task<SettingsActionResult> Sync(string section, string? subPage)
    {
        var next = State with { Section = section, SubPage = subPage };
        var user = await TryReadUserSettingsAsync();
        if (user is not null)
        {
            var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
            next = next with
            {
                DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? next.DisplayName : user.DisplayName,
                DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? next.DefaultModel : user.DefaultModel,
                StylePreset = string.IsNullOrWhiteSpace(user.StylePreset) ? next.StylePreset : user.StylePreset,
                TimeZone = string.IsNullOrWhiteSpace(user.TimeZone) ? next.TimeZone : user.TimeZone,
                Variables = vars,
                NotifyApprovals = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-approvals", next.NotifyApprovals),
                NotifyBackgroundJobs = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-jobs", next.NotifyBackgroundJobs),
                NotifyConnectionHealth = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-connections", next.NotifyConnectionHealth),
                QuietHoursEnabled = SettingsRules.ResolveStoredBool(vars, "settings.toggle.quiet-hours", next.QuietHoursEnabled),
            };
        }

        next = section switch
        {
            "apps" => next with { DeployedUnits = await TryReadDeployedUnitsAsync() },
            "notifications" => next with { PendingApprovals = await TryReadPendingApprovalsAsync() },
            "team" => next with
            {
                TeamRoster = await TryReadTeamRosterAsync(),
                FriendConnectionGrants = ParseFriendGrants(next.Variables) is { Length: > 0 } g ? g : next.FriendConnectionGrants,
            },
            _ => next,
        };

        await Show(next);
        return new SettingsActionResult($"Settings · {section}");
    }

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.Section, sync.SubPage);
    [On] public Task OnSetVariable(SettingsSetVariable req) => SetVariable(req);
    [On] public Task OnRedeemFriendCode(SettingsRedeemFriendCode req) => RedeemFriendCode(req);
    [On] public Task OnLookupHandle(SettingsLookupHandle req) => LookupHandle(req);
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));

    [On]
    public async Task OnTeamSynced(SettingsTeamSynced synced)
    {
        ArgumentNullException.ThrowIfNull(synced);
        var roster = await TryReadTeamRosterAsync();
        var grants = State.FriendConnectionGrants ?? [];
        if (!string.IsNullOrWhiteSpace(synced.RemovedAccount))
        {
            var prefix = synced.RemovedAccount + ":";
            grants = grants.Where(g => !g.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            await TryPersistFriendGrantsAsync(grants);
        }

        await Show(State with
        {
            Section = "team",
            SubPage = !string.IsNullOrWhiteSpace(synced.RemovedAccount) && string.Equals(State.SubPage, synced.RemovedAccount, StringComparison.OrdinalIgnoreCase) ? null : State.SubPage,
            ActiveFriendCode = synced.ActiveFriendCode ?? State.ActiveFriendCode,
            ActiveFriendCodeExpiresAt = synced.ActiveFriendCodeExpiresAt ?? State.ActiveFriendCodeExpiresAt,
            TeamRoster = roster,
            FriendConnectionGrants = grants,
            TeamError = synced.TeamError,
        });
    }
    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));
    [On] public Task OnMintFriendCode(SettingsMintFriendCode _) => MintFriendCode();
    [On] public Task OnUnfriend(SettingsUnfriend req) => Unfriend(req);
    [On] public Task OnSetFriendPermission(SettingsSetFriendPermission req) => SetFriendPermission(req);

    public async Task<SettingsActionResult> SetVariable(SettingsSetVariable request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("set-variable", SettingsRules.ValidateVariableKey(request.Key)) is { } refused)
        {
            await PublishEphemeral(refused.Rejection);
            return new SettingsActionResult(string.Join(" ", refused.Rejection.Messages), refused.Rejection);
        }

        var key = request.Key!.Trim();
        var val = request.Value ?? string.Empty;
        var updated = await UserSettings.SetVariable(key, val);
        var vars = (updated.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        await Show(State with { Section = "variables", Variables = vars });
        return new SettingsActionResult($"Saved variable {key}.", NavigateSection: "variables");
    }

    public async Task<SettingsActionResult> MintFriendCode()
    {
        if (Friends is not { } friends)
        {
            await Show(State with { Section = "team", TeamError = "Friends directory is unavailable." });
            return new SettingsActionResult("Friends directory is unavailable.", NavigateSection: "team");
        }

        try
        {
            var code = await friends.Mint();
            var roster = await TryReadTeamRosterAsync();
            await Show(State with
            {
                Section = "team",
                ActiveFriendCode = code.Value,
                ActiveFriendCodeExpiresAt = Context.Time.GetUtcNow().AddHours(24),
                TeamRoster = roster,
                TeamError = null,
            });
            return new SettingsActionResult("Minted 24h friend code.", NavigateSection: "team");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to mint 24h friend code.");
            await Show(State with { Section = "team", TeamError = ex.Message });
            return new SettingsActionResult(ex.Message, NavigateSection: "team");
        }
    }

    public async Task<SettingsActionResult> RedeemFriendCode(SettingsRedeemFriendCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = request.Code?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !Code.TryParse(raw, out var code))
        {
            var rejected = new Rejected("redeem-friend-code", ["invalid_code"], ["Enter a valid 24h friend code to redeem."]);
            await PublishEphemeral(rejected);
            return new SettingsActionResult(string.Join(" ", rejected.Messages), rejected);
        }

        if (Friends is not { } friends)
        {
            await Show(State with { Section = "team", TeamError = "Friends directory is unavailable." });
            return new SettingsActionResult("Friends directory is unavailable.", NavigateSection: "team");
        }

        try
        {
            var added = await friends.Redeem(code);
            var roster = await TryReadTeamRosterAsync();
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            await Show(State with { Section = "team", TeamRoster = roster, TeamError = null });
            return new SettingsActionResult($"Connected with {label}.", NavigateSection: "team");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to redeem friend code.");
            await Show(State with { Section = "team", TeamError = ex.Message });
            return new SettingsActionResult(ex.Message, NavigateSection: "team");
        }
    }

    public async Task<SettingsActionResult> Unfriend(SettingsUnfriend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = request.Account?.Trim();
        if (string.IsNullOrWhiteSpace(account))
        {
            var rejected = new Rejected("unfriend", ["invalid_account"], ["Specify an account to remove."]);
            await PublishEphemeral(rejected);
            return new SettingsActionResult(string.Join(" ", rejected.Messages), rejected);
        }

        if (Friends is not { } friends)
        {
            await Show(State with { Section = "team", TeamError = "Friends directory is unavailable." });
            return new SettingsActionResult("Friends directory is unavailable.", NavigateSection: "team");
        }

        try
        {
            await friends.Unfriend(new AccountId(account));
            var roster = await TryReadTeamRosterAsync();
            var prefix = account + ":";
            var remaining = (State.FriendConnectionGrants ?? []).Where(g => !g.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            await TryPersistFriendGrantsAsync(remaining);
            await Show(State with
            {
                Section = "team",
                SubPage = string.Equals(State.SubPage, account, StringComparison.OrdinalIgnoreCase) ? null : State.SubPage,
                TeamRoster = roster,
                FriendConnectionGrants = remaining,
                TeamError = null,
            });
            return new SettingsActionResult($"Removed {account} from People & Team.", NavigateSection: "team");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to unfriend account {Account}.", account);
            await Show(State with { Section = "team", TeamError = ex.Message });
            return new SettingsActionResult(ex.Message, NavigateSection: "team");
        }
    }

    public async Task<SettingsActionResult> LookupHandle(SettingsLookupHandle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = request.Handle?.Trim().TrimStart('@').Trim();
        if (string.IsNullOrWhiteSpace(raw) || !IHandleDirectory.IsValid(raw.ToLowerInvariant()))
        {
            const string err = "Handles must be 3-32 lowercase letters, digits, or hyphens.";
            await Show(State with { Section = "team", HandleLookupResult = null, TeamError = err });
            return new SettingsActionResult(err, NavigateSection: "team");
        }

        var normalized = IHandleDirectory.Normalize(raw);
        string? resolvedBrain = null;
        try { resolvedBrain = await Handles[IHandleDirectory.IdOf(normalized)].Resolve(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Handle lookup unavailable."); }

        var roster = State.TeamRoster ?? await TryReadTeamRosterAsync();
        var match = (roster ?? []).FirstOrDefault(f =>
            string.Equals(f.Account.Value, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Name, normalized, StringComparison.OrdinalIgnoreCase));

        var result = resolvedBrain is { Length: > 0 }
            ? $"@{normalized} · brain {resolvedBrain}"
            : match is not null ? $"@{normalized} · friend ({match.Brain.Value})" : $"@{normalized} not found";

        await Show(State with { Section = "team", HandleLookupResult = result, TeamError = null });
        return new SettingsActionResult(result, NavigateSection: "team");
    }

    public async Task<SettingsActionResult> SetFriendPermission(SettingsSetFriendPermission request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = request.Account?.Trim();
        var permission = request.Permission?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(permission))
        {
            var rejected = new Rejected("set-friend-permission", ["invalid_permission"], ["Specify an account and permission to update."]);
            await PublishEphemeral(rejected);
            return new SettingsActionResult(string.Join(" ", rejected.Messages), rejected);
        }

        var token = $"{account}:{permission}";
        var current = State.FriendConnectionGrants ?? [];
        var nextGrants = request.Allowed
            ? current.Contains(token, StringComparer.OrdinalIgnoreCase) ? current : [.. current, token]
            : current.Where(g => !string.Equals(g, token, StringComparison.OrdinalIgnoreCase)).ToArray();

        await TryPersistFriendGrantsAsync(nextGrants);
        await Show(State with { Section = "team", FriendConnectionGrants = nextGrants, TeamError = null });
        return new SettingsActionResult($"{(request.Allowed ? "Granted" : "Revoked")} '{permission}' for {account}.", NavigateSection: "team");
    }

    [On]
    public async Task OnToggled(Toggled toggled)
    {
        ArgumentNullException.ThrowIfNull(toggled);
        var key = SignalChild;
        var next = key switch
        {
            "notify-approvals" when State.NotifyApprovals != toggled.IsOn => State with { NotifyApprovals = toggled.IsOn },
            "notify-jobs" when State.NotifyBackgroundJobs != toggled.IsOn => State with { NotifyBackgroundJobs = toggled.IsOn },
            "notify-connections" when State.NotifyConnectionHealth != toggled.IsOn => State with { NotifyConnectionHealth = toggled.IsOn },
            "quiet-hours" when State.QuietHoursEnabled != toggled.IsOn => State with { QuietHoursEnabled = toggled.IsOn },
            _ => null,
        };
        if (next is null || string.IsNullOrEmpty(key)) { return; }

        try { await UserSettings.SetVariable($"settings.toggle.{key}", toggled.IsOn ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping notification toggle persistence."); }

        await Show(next);
    }

    protected override Node Render(WorkspacePrivacySettingsState state) => state.Section switch
    {
        "variables" => SettingsWorkspaceAndSystemView.RenderVariablesSection(state),
        "team" => SettingsWorkspaceAndSystemView.RenderTeamSection(state, state.SubPage, ChildBuilders),
        "notifications" => SettingsWorkspaceAndSystemView.RenderNotificationsSection(state, ChildBuilders),
        "keyboard" => SettingsWorkspaceAndSystemView.RenderKeyboardSection(),
        "danger" => SettingsWorkspaceAndSystemView.RenderDangerSection(),
        _ => SettingsWorkspaceAndSystemView.RenderAppsSection(state, state.SubPage),
    };

    private async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
    }

    private async Task<IReadOnlyList<string>> TryReadDeployedUnitsAsync()
    {
        try
        {
            if (SynapseStudio is not { } studio) { return State.DeployedUnits ?? []; }
            var deployed = await studio.List();
            return [.. deployed.Select(d => d.SourceKey).Where(k => !string.IsNullOrWhiteSpace(k)).OrderBy(k => k, StringComparer.Ordinal)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "SynapseStudio optional."); return State.DeployedUnits ?? []; }
    }

    private async Task<Friend[]?> TryReadTeamRosterAsync()
    {
        try { return Friends is { } friends ? await friends.List() : State.TeamRoster; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "FriendsNeuron optional."); return State.TeamRoster; }
    }

    private async Task<IReadOnlyList<Approval>> TryReadPendingApprovalsAsync()
    {
        try { return Approvals is { } approvals ? [.. await approvals.Pending()] : State.PendingApprovals ?? []; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ApprovalsNeuron optional."); return State.PendingApprovals ?? []; }
    }

    private async Task TryPersistFriendGrantsAsync(string[] grants)
    {
        try { await UserSettings.SetVariable(SettingsRules.FriendGrantsVariable, string.Join(',', grants)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Skipping friend grants persistence."); }
    }

    internal static string[] ParseFriendGrants(IReadOnlyList<UserVariableEntry>? variables)
    {
        var raw = variables?.FirstOrDefault(static v => string.Equals(v.Key, SettingsRules.FriendGrantsVariable, StringComparison.Ordinal))?.Value;
        return string.IsNullOrWhiteSpace(raw) ? [] : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
