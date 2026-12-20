using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings.Sections;

public sealed class WorkspaceSettingsDomain
{
    public async Task<WorkspacePrivacySettingsState> HydrateAsync(
        SettingsTurn turn, WorkspacePrivacySettingsState current, string section, UserSettingsState? user)
    {
        var next = current.HydrateFromUser(user);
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
        var value = request.Value ?? string.Empty;
        var updated = await turn.UserSettings.SetVariable(key, value);
        await SyncCompanionAggregateAsync(turn, key, value);
        var vars = (updated.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        var navSection = key.StartsWith("companion.", StringComparison.OrdinalIgnoreCase) ? null : "variables";
        return (state with { Workspace = state.Workspace with { Variables = vars } }, new SettingsActionResult($"Saved variable {key}.", NavigateSection: navSection));
    }

    private static async Task SyncCompanionAggregateAsync(SettingsTurn turn, string key, string value)
    {
        if (!key.StartsWith("companion.", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (turn.OptionalNeuron<ICompanion>(ICompanion.DefaultKey) is not { } companion)
        {
            return;
        }

        try
        {
            if (string.Equals(key, CompanionSection.MascotPersonaVariable, StringComparison.OrdinalIgnoreCase))
            {
                await companion.SelectMascot(value);
            }
            else if (string.Equals(key, CompanionSection.FloatingOrbVariable, StringComparison.OrdinalIgnoreCase)
                && bool.TryParse(value, out var orbEnabled))
            {
                await companion.SetEnabled(orbEnabled);
            }
            else if (string.Equals(key, CompanionSection.MatchFlavorVariable, StringComparison.OrdinalIgnoreCase)
                && bool.TryParse(value, out var matchFlavor))
            {
                await companion.SetMatchThemeFlavor(matchFlavor);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            turn.Log.LogWarning(ex, "Failed to sync companion aggregate for {Key}.", key);
        }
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
            var ws = await SyncTeamRosterStateAsync(turn, state.Workspace with { ActiveFriendCode = code.Value, ActiveFriendCodeExpiresAt = turn.Time.GetUtcNow().AddHours(24), TeamError = null });
            return state with { Section = "team", Workspace = ws, Status = "Minted 24h friend code." };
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
            var ws = await SyncTeamRosterStateAsync(turn, state.Workspace with { TeamError = null });
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            return (state with { Section = "team", Workspace = ws, Status = $"Connected with {label}." }, null);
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
            await WorkspaceOffersHelper.TryRevokeAllOffersAsync(turn, account);
            var clearSubPage = string.Equals(state.SubPage, account, StringComparison.OrdinalIgnoreCase) ? null : state.SubPage;
            var ws = await SyncTeamRosterStateAsync(turn, state.Workspace with { TeamError = null });
            return (state with { Section = "team", SubPage = clearSubPage, Workspace = ws, Status = $"Removed {account} from People & Team." }, null);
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
            return (state with { Workspace = state.Workspace with { HandleLookupResult = null, TeamError = err } }, new SettingsActionResult(err, NavigateSection: "team"));
        }

        var normalized = IHandleDirectory.Normalize(raw);
        string? resolvedBrain = null;
        try { resolvedBrain = await turn.Brain.Get<IHandleDirectory>(IHandleDirectory.IdOf(normalized)).Resolve(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { turn.Log.LogDebug(ex, "Handle lookup unavailable."); }

        var roster = state.Workspace.TeamRoster ?? await TryReadTeamRosterAsync(turn, state.Workspace);
        var match = (roster ?? []).FirstOrDefault(f => string.Equals(f.Account.Value, normalized, StringComparison.OrdinalIgnoreCase) || string.Equals(f.Name, normalized, StringComparison.OrdinalIgnoreCase));
        var result = resolvedBrain is { Length: > 0 } ? $"@{normalized} · brain {resolvedBrain}" : match is not null ? $"@{normalized} · friend ({match.Brain.Value})" : $"@{normalized} not found";
        return (state with { Workspace = state.Workspace with { HandleLookupResult = result, TeamError = null } }, new SettingsActionResult(result, NavigateSection: "team"));
    }

    public async Task<(SettingsAppState Next, SettingsActionResult Outcome)> SetFriendPermissionAsync(
        SettingsTurn turn, SettingsAppState state, SettingsSetFriendPermission request)
    {
        var account = request.Account?.Trim();
        var permission = request.Permission?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(permission) || turn.BrainId is not { } brain)
        {
            return (state, SettingsActionResult.Refused(new Rejected("set-friend-permission", ["invalid_permission"], ["Specify an account and permission to update."])));
        }

        if (await WorkspaceOffersHelper.ApplyOfferPermissionAsync(turn, brain, account, permission, request.Allowed) is { } refused)
        {
            return (state, SettingsActionResult.Refused(refused));
        }

        var nextWs = state.Workspace with { FriendConnectionGrants = await WorkspaceOffersHelper.TryReadFriendOfferTokensAsync(turn), TeamError = null };
        return (state with { Workspace = nextWs }, new SettingsActionResult($"{(request.Allowed ? "Granted" : "Revoked")} '{permission}' for {account}.", NavigateSection: "team"));
    }

    public async Task<SettingsAppState?> HandleToggledAsync(SettingsTurn turn, SettingsAppState state, string key, bool isOn)
    {
        var nextWs = state.Workspace.ApplyNotificationToggle(key, isOn);
        if (nextWs == state.Workspace) { return null; }
        if (!await turn.TrySetToggleVariableAsync(key, isOn))
        {
            const string notSaved = "Not saved: the notification toggle could not be written to this brain.";
            return state with { Status = notSaved, LastRejection = new Rejected("settings.set-toggle", ["persistence-failed"], [notSaved]) };
        }

        return state with { Workspace = nextWs, LastRejection = null };
    }

    private static async Task<SettingsAppState> TeamFailedStateAsync(SettingsTurn turn, SettingsAppState state, string error)
        => state with { Section = "team", Workspace = await SyncTeamRosterStateAsync(turn, state.Workspace with { TeamError = error }), Status = error };

    private static async Task<WorkspacePrivacySettingsState> SyncTeamRosterStateAsync(SettingsTurn turn, WorkspacePrivacySettingsState basis)
        => basis with { TeamRoster = await TryReadTeamRosterAsync(turn, basis), FriendConnectionGrants = await WorkspaceOffersHelper.TryReadFriendOfferTokensAsync(turn) };

    private static async Task<Friend[]?> TryReadTeamRosterAsync(SettingsTurn turn, WorkspacePrivacySettingsState current)
        => await turn.ReadOptionalAsync<IFriends, Friend[]>(FriendsDefaults.KeyPart, static f => f.List(), "FriendsNeuron") ?? current.TeamRoster;

    private static async Task<IReadOnlyList<Approval>> TryReadPendingApprovalsAsync(SettingsTurn turn, WorkspacePrivacySettingsState current)
        => await turn.ReadOptionalAsync<IApprovals, IReadOnlyList<Approval>>("approvals/index", static a => a.Pending(), "ApprovalsNeuron") ?? current.PendingApprovals ?? [];
}
