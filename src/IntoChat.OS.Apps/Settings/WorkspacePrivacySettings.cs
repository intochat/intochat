/*
# WorkspacePrivacySettings
Sub-screen for workspace export/import, friend circle permissions, and privacy controls under System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public sealed record WorkspacePrivacySettingsState(
    string Section = "variables",
    string? SubPage = null,
    string DisplayName = "User",
    string DefaultModel = "",
    string StylePreset = "warm-paper",
    string TimeZone = "UTC",
    IReadOnlyList<UserVariableEntry>? Variables = null,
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
/// Notifications &amp; Approvals, and Keyboard shortcuts.
/// </summary>
[Neuron("settings.workspace")]
public sealed class WorkspacePrivacySettings : AggregateScreen<WorkspacePrivacySettingsState>
{
    private const string ConversationType = "conversation";

    private IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    private IApprovals? Approvals => OptionalNeuron<IApprovals>("approvals/index");
    private IFriends? Friends => OptionalNeuron<IFriends>(FriendsDefaults.KeyPart);
    private IOffers Offers => Context.Offers;

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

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
        switch (SignalChild)
        {
            case SettingsControls.FriendHandle:
                await Report(LookupHandle(new SettingsLookupHandle(Val("handle"))));
                break;
            // A friend code is redeemed by Settings, the screen a person acts through on the friends directory (PersonActs).
            case SettingsControls.FriendRedeem:
                await Publish(new SettingsRedeemFriendCode(Val("code")));
                break;
        }
    }

    // Settings hears every action's outcome: it shows the status, or the rejection banner and the Rejected an operation caller reads.
    private async Task Report(Task<SettingsActionResult> action) => await Publish((await action).ToOutcome());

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
            "notifications" => next with { PendingApprovals = await TryReadPendingApprovalsAsync() },
            "team" => next with
            {
                TeamRoster = await TryReadTeamRosterAsync(),
                FriendConnectionGrants = await TryReadFriendOfferTokensAsync(),
            },
            _ => next,
        };

        await Show(next);
        return new SettingsActionResult($"Settings · {section}");
    }

    [On] public Task OnSync(SettingsSubScreenSync sync) => Sync(sync.Section, sync.SubPage);
    [On] public Task OnSetVariable(SettingsSetVariable req) => Report(SetVariable(req));
    [On] public Task OnLookupHandle(SettingsLookupHandle req) => Report(LookupHandle(req));
    [On] public Task OnNavigate(SettingsNavigate nav) => Publish(new SettingsSubScreenNavRequested(nav.Section, nav.SubPage, nav.Sheet));

    [On] public Task OnGoBack(SettingsGoBack _) => Publish(new SettingsSubScreenNavRequested(GoBack: true));

    [On]
    public async Task OnTeamSynced(SettingsTeamSynced synced)
    {
        ArgumentNullException.ThrowIfNull(synced);
        var roster = await TryReadTeamRosterAsync();
        if (!string.IsNullOrWhiteSpace(synced.RemovedAccount))
        {
            await TryRevokeAllOffersAsync(synced.RemovedAccount);
        }

        var grants = await TryReadFriendOfferTokensAsync();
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

    [On] public Task OnSetFriendPermission(SettingsSetFriendPermission req) => Report(SetFriendPermission(req));

    public async Task<SettingsActionResult> SetVariable(SettingsSetVariable request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("set-variable", SettingsRules.ValidateVariableKey(request.Key)) is { } refused)
        {
            return SettingsActionResult.Refused(refused.Rejection);
        }

        var key = request.Key!.Trim();
        var val = request.Value ?? string.Empty;
        var updated = await UserSettings.SetVariable(key, val);
        var vars = (updated.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        await Show(State with { Section = "variables", Variables = vars });
        return new SettingsActionResult($"Saved variable {key}.", NavigateSection: "variables");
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
        try { resolvedBrain = await Brain.Get<IHandleDirectory>(IHandleDirectory.IdOf(normalized)).Resolve(); }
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
            return SettingsActionResult.Refused(rejected);
        }

        var brain = Id.Brain;
        if (!TryResolveOfferTarget(brain, permission, out var resource, out var role, out var matchType))
        {
            var rejected = new Rejected("set-friend-permission", ["invalid_permission"], [$"Unsupported permission '{permission}'."]);
            return SettingsActionResult.Refused(rejected);
        }

        try
        {
            if (request.Allowed)
            {
                await Offers.Offer(resource, account, role);
            }
            else
            {
                var current = await Offers.List();
                foreach (var offer in current)
                {
                    if (string.Equals(offer.To, account, StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(offer.Resource.Type, matchType, StringComparison.Ordinal) || offer.Resource == resource))
                    {
                        await Offers.Revoke(offer.Resource, offer.To);
                    }
                }
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            return SettingsActionResult.Refused(new Rejected("set-friend-permission", ["offer_refused"], [ex.Message]));
        }

        var nextGrants = await TryReadFriendOfferTokensAsync();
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
        _ => SettingsWorkspaceAndSystemView.RenderVariablesSection(state),
    };

    private async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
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

    private async Task<string[]> TryReadFriendOfferTokensAsync()
    {
        try
        {
            var offers = await Offers.List();
            return [.. offers.Select(ToGrantToken).Distinct(StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "IOffers optional.");
            return [];
        }
    }

    private async Task TryRevokeAllOffersAsync(string account)
    {
        try { await Offers.RevokeAll(account); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IOffers.RevokeAll optional."); }
    }

    private static bool TryResolveOfferTarget(
        BrainId brain,
        string permission,
        out NeuronId resource,
        out Role role,
        out string matchType)
    {
        switch (permission)
        {
            case "files.read":
                resource = FileSharesDefaults.Id(brain.Value);
                role = Role.Viewer;
                matchType = FileSharesDefaults.TypeName;
                return true;
            case "rooms.edit":
                resource = new NeuronId(brain, ConversationType, "default");
                role = Role.Editor;
                matchType = ConversationType;
                return true;
            default:
                if (NeuronId.TryParse(permission, out var parsed) && parsed.Brain == brain)
                {
                    resource = parsed;
                    role = Role.Viewer;
                    matchType = parsed.Type;
                    return true;
                }

                resource = default;
                role = default;
                matchType = string.Empty;
                return false;
        }
    }

    private static string ToGrantToken(Offer offer) => offer.Resource.Type switch
    {
        FileSharesDefaults.TypeName => $"{offer.To}:files.read",
        ConversationType => $"{offer.To}:rooms.edit",
        _ => $"{offer.To}:{offer.Resource.Type}/{offer.Resource.Key}:{offer.Role.ToString().ToLowerInvariant()}",
    };
}
