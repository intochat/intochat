/*
# WorkspaceSettingsDomain
Bounded Variables & Secrets, People & Team, Notifications & Approvals, and Keyboard domain slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Rules;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using IntoChat.OS.UI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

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
    public WorkspacePrivacySettingsState() : this(DefaultModel: "") { }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [Invariant("Stored configuration variables carry non-empty keys."), JsonIgnore]
    public bool ValidVariablesInvariant => (Variables ?? []).All(static v => !string.IsNullOrWhiteSpace(v.Key));

    [IgnoreExplore]
    public WorkspacePrivacySettingsState HydrateFromUser(string section, string? subPage, UserSettingsState? user)
    {
        var next = this with { Section = section, SubPage = subPage };
        if (user is null) { return next; }
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return next with
        {
            DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? next.DisplayName : user.DisplayName,
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? next.DefaultModel : user.DefaultModel,
            StylePreset = string.IsNullOrWhiteSpace(user.StylePreset) ? next.StylePreset : SettingChoices.NormalizeStylePreset(user.StylePreset),
            TimeZone = string.IsNullOrWhiteSpace(user.TimeZone) ? next.TimeZone : user.TimeZone,
            Variables = vars,
            NotifyApprovals = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-approvals", next.NotifyApprovals),
            NotifyBackgroundJobs = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-jobs", next.NotifyBackgroundJobs),
            NotifyConnectionHealth = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-connections", next.NotifyConnectionHealth),
            QuietHoursEnabled = SettingsRules.ResolveStoredBool(vars, "settings.toggle.quiet-hours", next.QuietHoursEnabled),
        };
    }

    [IgnoreExplore]
    public WorkspacePrivacySettingsState ApplyNotificationToggle(string key, bool isOn) => key switch
    {
        "notify-approvals" => this with { NotifyApprovals = isOn },
        "notify-jobs" => this with { NotifyBackgroundJobs = isOn },
        "notify-connections" => this with { NotifyConnectionHealth = isOn },
        "quiet-hours" => this with { QuietHoursEnabled = isOn },
        _ => this,
    };
}

public sealed class WorkspaceSettingsDomain
{
    private const string ConversationType = "conversation";

    public async Task<WorkspacePrivacySettingsState> HydrateAsync(
        SettingsTurn turn, WorkspacePrivacySettingsState current, string section, string? subPage, UserSettingsState? user)
    {
        var next = current.HydrateFromUser(section, subPage, user);
        return section switch
        {
            "notifications" => next with { PendingApprovals = await TryReadPendingApprovalsAsync(turn, next) },
            "team" => await SyncTeamRosterStateAsync(turn, next),
            _ => next,
        };
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetVariableAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetVariable request)
    {
        if (Decision.Check("set-variable", SettingsRules.ValidateVariableKey(request.Key)) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused.Rejection));
        }

        var key = request.Key!.Trim();
        var updated = await turn.UserSettings.SetVariable(key, request.Value ?? string.Empty);
        var vars = (updated.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return (
            state with { Workspace = state.Workspace with { Section = "variables", Variables = vars } },
            new SettingsActionResult($"Saved variable {key}.", NavigateSection: "variables"));
    }

    public async Task<SettingsAppState> MintFriendCodeAsync(SettingsTurn turn, SettingsAppState state)
    {
        if (turn.OptionalNeuron<IFriends>(FriendsDefaults.KeyPart) is not { } friends)
        {
            return await TeamFailedStateAsync(turn, state, "Friends directory is unavailable.");
        }
        try
        {
            var code = await friends.Mint();
            var expiresAt = turn.Time.GetUtcNow().AddHours(24);
            var workspace = await SyncTeamRosterStateAsync(turn, state.Workspace with
            {
                Section = "team",
                ActiveFriendCode = code.Value,
                ActiveFriendCodeExpiresAt = expiresAt,
                TeamError = null,
            });
            return state with { Section = "team", Workspace = workspace, Status = "Minted 24h friend code." };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Failed to mint 24h friend code.");
            return await TeamFailedStateAsync(turn, state, ex.Message);
        }
    }

    public async Task<(SettingsAppState Next, Rejected? Rejection)> RedeemFriendCodeAsync(
        SettingsTurn turn, SettingsAppState state, SettingsRedeemFriendCode request)
    {
        var raw = request.Code?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !Code.TryParse(raw, out var code))
        {
            return (state, new Rejected("redeem-friend-code", ["invalid_code"], ["Enter a valid 24h friend code to redeem."]));
        }
        if (turn.OptionalNeuron<IFriends>(FriendsDefaults.KeyPart) is not { } friends)
        {
            return (await TeamFailedStateAsync(turn, state, "Friends directory is unavailable."), null);
        }

        try
        {
            var added = await friends.Redeem(code);
            var workspace = await SyncTeamRosterStateAsync(turn, state.Workspace with { Section = "team", TeamError = null });
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            return (state with { Section = "team", Workspace = workspace, Status = $"Connected with {label}." }, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Failed to redeem friend code.");
            return (await TeamFailedStateAsync(turn, state, ex.Message), null);
        }
    }

    public async Task<(SettingsAppState Next, Rejected? Rejection)> UnfriendAsync(
        SettingsTurn turn, SettingsAppState state, SettingsUnfriend request)
    {
        var account = request.Account?.Trim();
        if (string.IsNullOrWhiteSpace(account))
        {
            return (state, new Rejected("unfriend", ["invalid_account"], ["Specify an account to remove."]));
        }
        if (turn.OptionalNeuron<IFriends>(FriendsDefaults.KeyPart) is not { } friends)
        {
            return (await TeamFailedStateAsync(turn, state, "Friends directory is unavailable."), null);
        }

        try
        {
            await friends.Unfriend(new AccountId(account));
            await TryRevokeAllOffersAsync(turn, account);
            var clearSubPage = string.Equals(state.SubPage, account, StringComparison.OrdinalIgnoreCase) ? null : state.SubPage;
            var workspace = await SyncTeamRosterStateAsync(turn, state.Workspace with { Section = "team", SubPage = clearSubPage, TeamError = null });
            return (state with { Section = "team", SubPage = clearSubPage, Workspace = workspace, Status = $"Removed {account} from People & Team." }, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Failed to unfriend account {Account}.", account);
            return (await TeamFailedStateAsync(turn, state, ex.Message), null);
        }
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> LookupHandleAsync(
        SettingsTurn turn, SettingsAppState state, SettingsLookupHandle request)
    {
        var raw = request.Handle?.Trim().TrimStart('@').Trim();
        if (string.IsNullOrWhiteSpace(raw) || !IHandleDirectory.IsValid(raw.ToLowerInvariant()))
        {
            const string err = "Handles must be 3-32 lowercase letters, digits, or hyphens.";
            return (state with { Workspace = state.Workspace with { Section = "team", HandleLookupResult = null, TeamError = err } },
                new SettingsActionResult(err, NavigateSection: "team"));
        }

        var normalized = IHandleDirectory.Normalize(raw);
        string? resolvedBrain = null;
        try { resolvedBrain = await turn.Brain.Get<IHandleDirectory>(IHandleDirectory.IdOf(normalized)).Resolve(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Handle lookup unavailable."); }

        var roster = state.Workspace.TeamRoster ?? await TryReadTeamRosterAsync(turn, state.Workspace);
        var match = (roster ?? []).FirstOrDefault(f =>
            string.Equals(f.Account.Value, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Name, normalized, StringComparison.OrdinalIgnoreCase));

        var result = resolvedBrain is { Length: > 0 }
            ? $"@{normalized} · brain {resolvedBrain}"
            : match is not null ? $"@{normalized} · friend ({match.Brain.Value})" : $"@{normalized} not found";

        return (state with { Workspace = state.Workspace with { Section = "team", HandleLookupResult = result, TeamError = null } },
            new SettingsActionResult(result, NavigateSection: "team"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetFriendPermissionAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetFriendPermission request)
    {
        var account = request.Account?.Trim();
        var permission = request.Permission?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(permission))
        {
            return (state, SettingsActionResult.Refused(new Rejected("set-friend-permission", ["invalid_permission"], ["Specify an account and permission to update."])));
        }
        if (turn.BrainId is not { } brain || !TryResolveOfferTarget(brain, permission, out var resource, out var role, out var matchType))
        {
            return (state, SettingsActionResult.Refused(new Rejected("set-friend-permission", ["invalid_permission"], [$"Unsupported permission '{permission}'.'"])));
        }

        try
        {
            if (request.Allowed)
            {
                await turn.Offers.Offer(resource, account, role);
            }
            else
            {
                foreach (var offer in await turn.Offers.List())
                {
                    if (string.Equals(offer.To, account, StringComparison.OrdinalIgnoreCase)
                        && (string.Equals(offer.Resource.Type, matchType, StringComparison.Ordinal) || offer.Resource == resource))
                    {
                        await turn.Offers.Revoke(offer.Resource, offer.To);
                    }
                }
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            return (state, SettingsActionResult.Refused(new Rejected("set-friend-permission", ["offer_refused"], [ex.Message])));
        }

        var nextWorkspace = state.Workspace with { Section = "team", FriendConnectionGrants = await TryReadFriendOfferTokensAsync(turn), TeamError = null };
        return (
            state with { Workspace = nextWorkspace },
            new SettingsActionResult($"{(request.Allowed ? "Granted" : "Revoked")} '{permission}' for {account}.", NavigateSection: "team"));
    }

    public async Task<SettingsAppState?> HandleToggledAsync(SettingsTurn turn, SettingsAppState state, string key, bool isOn)
    {
        var nextWorkspace = state.Workspace.ApplyNotificationToggle(key, isOn);
        if (nextWorkspace == state.Workspace) { return null; }
        if (!await turn.TrySetToggleVariableAsync(key, isOn))
        {
            const string notSaved = "Not saved: the notification toggle could not be written to this brain.";
            return state with
            {
                Status = notSaved,
                LastRejection = new Rejected("settings.set-toggle", ["persistence-failed"], [notSaved]),
            };
        }
        return state with { Workspace = nextWorkspace, LastRejection = null };
    }

    private static async Task<SettingsAppState> TeamFailedStateAsync(SettingsTurn turn, SettingsAppState state, string error)
    {
        var workspace = await SyncTeamRosterStateAsync(turn, state.Workspace with { Section = "team", TeamError = error });
        return state with { Section = "team", Workspace = workspace, Status = error };
    }

    private static async Task<WorkspacePrivacySettingsState> SyncTeamRosterStateAsync(SettingsTurn turn, WorkspacePrivacySettingsState basis)
        => basis with { TeamRoster = await TryReadTeamRosterAsync(turn, basis), FriendConnectionGrants = await TryReadFriendOfferTokensAsync(turn) };

    private static async Task<Friend[]?> TryReadTeamRosterAsync(SettingsTurn turn, WorkspacePrivacySettingsState current)
    {
        try { return turn.OptionalNeuron<IFriends>(FriendsDefaults.KeyPart) is { } friends ? await friends.List() : current.TeamRoster; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "FriendsNeuron optional."); return current.TeamRoster; }
    }

    private static async Task<IReadOnlyList<Approval>> TryReadPendingApprovalsAsync(SettingsTurn turn, WorkspacePrivacySettingsState current)
    {
        try { return turn.OptionalNeuron<IApprovals>("approvals/index") is { } approvals ? [.. await approvals.Pending()] : current.PendingApprovals ?? []; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "ApprovalsNeuron optional."); return current.PendingApprovals ?? []; }
    }

    private static async Task<string[]> TryReadFriendOfferTokensAsync(SettingsTurn turn)
    {
        try { return [.. (await turn.Offers.List()).Select(ToGrantToken).Distinct(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IOffers optional."); return []; }
    }

    private static async Task TryRevokeAllOffersAsync(SettingsTurn turn, string account)
    {
        try { await turn.Offers.RevokeAll(account); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "IOffers.RevokeAll optional."); }
    }

    private static bool TryResolveOfferTarget(BrainId brain, string permission, out NeuronId resource, out Role role, out string matchType)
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
