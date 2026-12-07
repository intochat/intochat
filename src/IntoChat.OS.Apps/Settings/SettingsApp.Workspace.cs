/*
# SettingsApp.Workspace
Bounded Variables & Secrets, People & Team, Notifications & Approvals, and Keyboard slice of System Settings.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.Modules.Identity.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Handles;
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
    public WorkspacePrivacySettingsState() : this(DefaultModel: "") { }

    public string DefaultModel { get; init; } = DefaultModel ?? string.Empty;

    [Invariant("Stored configuration variables carry non-empty keys."), JsonIgnore]
    public bool ValidVariablesInvariant => (Variables ?? []).All(static v => !string.IsNullOrWhiteSpace(v.Key));
}

public sealed partial class SettingsApp
{
    private const string ConversationType = "conversation";

    private IApprovals? Approvals => OptionalNeuron<IApprovals>("approvals/index");
    private IFriends? Friends => OptionalNeuron<IFriends>(FriendsDefaults.KeyPart);
    private IOffers Offers => Context.Offers;

    private Node RenderWorkspaceSlice(WorkspacePrivacySettingsState state) => state.Section switch
    {
        "variables" => SettingsWorkspaceAndSystemView.RenderVariablesSection(state),
        "team" => SettingsWorkspaceAndSystemView.RenderTeamSection(state, state.SubPage, ChildBuilders),
        "notifications" => SettingsWorkspaceAndSystemView.RenderNotificationsSection(state, ChildBuilders),
        "keyboard" => SettingsWorkspaceAndSystemView.RenderKeyboardSection(),
        _ => SettingsWorkspaceAndSystemView.RenderVariablesSection(state),
    };

    private async Task<WorkspacePrivacySettingsState> HydrateWorkspaceSliceAsync(
        WorkspacePrivacySettingsState current, string section, string? subPage, UserSettingsState? user)
    {
        var next = current with { Section = section, SubPage = subPage };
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

        return section switch
        {
            "notifications" => next with { PendingApprovals = await TryReadPendingApprovalsAsync() },
            "team" => await SyncTeamRosterStateAsync(next),
            _ => next,
        };
    }

    [On]
    public async Task SetVariable(SettingsSetVariable request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (Decision.Check("set-variable", SettingsRules.ValidateVariableKey(request.Key)) is { } refused) { await RejectAsync(refused.Rejection); return; }

        var key = request.Key!.Trim();
        var updated = await UserSettings.SetVariable(key, request.Value ?? string.Empty);
        var vars = (updated.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        await ApplyOutcomeAsync(
            State with { Workspace = State.Workspace with { Section = "variables", Variables = vars } },
            new SettingsActionResult($"Saved variable {key}.", NavigateSection: "variables"));
    }

    [On]
    public async Task MintFriendCode(SettingsMintFriendCode _)
    {
        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }
        try
        {
            var code = await friends.Mint();
            var expiresAt = Context.Time.GetUtcNow().AddHours(24);
            var workspace = await SyncTeamRosterStateAsync(State.Workspace with
            {
                Section = "team",
                ActiveFriendCode = code.Value,
                ActiveFriendCodeExpiresAt = expiresAt,
                TeamError = null,
            });
            await UpdateAsync(State with { Section = "team", Workspace = workspace, Status = "Minted 24h friend code." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to mint 24h friend code.");
            await TeamFailedAsync(ex.Message);
        }
    }

    [On]
    public async Task RedeemFriendCode(SettingsRedeemFriendCode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var raw = request.Code?.Trim();
        if (string.IsNullOrWhiteSpace(raw) || !Code.TryParse(raw, out var code))
        {
            await RejectAsync(new Rejected("redeem-friend-code", ["invalid_code"], ["Enter a valid 24h friend code to redeem."]));
            return;
        }
        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }

        try
        {
            var added = await friends.Redeem(code);
            var workspace = await SyncTeamRosterStateAsync(State.Workspace with { Section = "team", TeamError = null });
            var label = string.IsNullOrWhiteSpace(added.Name) ? $"@{added.Account.Value}" : added.Name;
            await UpdateAsync(State with { Section = "team", Workspace = workspace, Status = $"Connected with {label}." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to redeem friend code.");
            await TeamFailedAsync(ex.Message);
        }
    }

    [On]
    public async Task Unfriend(SettingsUnfriend request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = request.Account?.Trim();
        if (string.IsNullOrWhiteSpace(account)) { await RejectAsync(new Rejected("unfriend", ["invalid_account"], ["Specify an account to remove."])); return; }
        if (Friends is not { } friends) { await TeamFailedAsync("Friends directory is unavailable."); return; }

        try
        {
            await friends.Unfriend(new AccountId(account));
            await TryRevokeAllOffersAsync(account);
            var clearSubPage = string.Equals(State.SubPage, account, StringComparison.OrdinalIgnoreCase) ? null : State.SubPage;
            var workspace = await SyncTeamRosterStateAsync(State.Workspace with { Section = "team", SubPage = clearSubPage, TeamError = null });
            await UpdateAsync(State with { Section = "team", SubPage = clearSubPage, Workspace = workspace, Status = $"Removed {account} from People & Team." });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogWarning(ex, "Failed to unfriend account {Account}.", account);
            await TeamFailedAsync(ex.Message);
        }
    }

    [On]
    public async Task LookupHandle(SettingsLookupHandle request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (next, outcome) = await LookupHandleCoreAsync(request);
        await ApplyOutcomeAsync(next, outcome);
    }

    [On]
    public async Task SetFriendPermission(SettingsSetFriendPermission request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var account = request.Account?.Trim();
        var permission = request.Permission?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(permission))
        {
            await RejectAsync(new Rejected("set-friend-permission", ["invalid_permission"], ["Specify an account and permission to update."]));
            return;
        }
        if (!TryResolveOfferTarget(Id.Brain, permission, out var resource, out var role, out var matchType))
        {
            await RejectAsync(new Rejected("set-friend-permission", ["invalid_permission"], [$"Unsupported permission '{permission}'."]));
            return;
        }

        try
        {
            if (request.Allowed)
            {
                await Offers.Offer(resource, account, role);
            }
            else
            {
                foreach (var offer in await Offers.List())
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
            await RejectAsync(new Rejected("set-friend-permission", ["offer_refused"], [ex.Message]));
            return;
        }

        var nextWorkspace = State.Workspace with { Section = "team", FriendConnectionGrants = await TryReadFriendOfferTokensAsync(), TeamError = null };
        await ApplyOutcomeAsync(
            State with { Workspace = nextWorkspace },
            new SettingsActionResult($"{(request.Allowed ? "Granted" : "Revoked")} '{permission}' for {account}.", NavigateSection: "team"));
    }

    private async Task<(SettingsAppState Next, SettingsActionResult Outcome)> LookupHandleCoreAsync(SettingsLookupHandle request)
    {
        var raw = request.Handle?.Trim().TrimStart('@').Trim();
        if (string.IsNullOrWhiteSpace(raw) || !IHandleDirectory.IsValid(raw.ToLowerInvariant()))
        {
            const string err = "Handles must be 3-32 lowercase letters, digits, or hyphens.";
            return (State with { Workspace = State.Workspace with { Section = "team", HandleLookupResult = null, TeamError = err } },
                new SettingsActionResult(err, NavigateSection: "team"));
        }

        var normalized = IHandleDirectory.Normalize(raw);
        string? resolvedBrain = null;
        try { resolvedBrain = await Brain.Get<IHandleDirectory>(IHandleDirectory.IdOf(normalized)).Resolve(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "Handle lookup unavailable."); }

        var roster = State.Workspace.TeamRoster ?? await TryReadTeamRosterAsync();
        var match = (roster ?? []).FirstOrDefault(f =>
            string.Equals(f.Account.Value, normalized, StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Name, normalized, StringComparison.OrdinalIgnoreCase));

        var result = resolvedBrain is { Length: > 0 }
            ? $"@{normalized} · brain {resolvedBrain}"
            : match is not null ? $"@{normalized} · friend ({match.Brain.Value})" : $"@{normalized} not found";

        return (State with { Workspace = State.Workspace with { Section = "team", HandleLookupResult = result, TeamError = null } },
            new SettingsActionResult(result, NavigateSection: "team"));
    }

    private async Task TeamFailedAsync(string error)
    {
        var workspace = await SyncTeamRosterStateAsync(State.Workspace with { Section = "team", TeamError = error });
        await UpdateAsync(State with { Section = "team", Workspace = workspace, Status = error });
    }

    private async Task<WorkspacePrivacySettingsState> SyncTeamRosterStateAsync(WorkspacePrivacySettingsState basis)
        => basis with { TeamRoster = await TryReadTeamRosterAsync(), FriendConnectionGrants = await TryReadFriendOfferTokensAsync() };

    private async Task HandleWorkspaceToggledAsync(string key, bool isOn)
    {
        var workspace = State.Workspace;
        var nextWorkspace = key switch
        {
            "notify-approvals" when workspace.NotifyApprovals != isOn => workspace with { NotifyApprovals = isOn },
            "notify-jobs" when workspace.NotifyBackgroundJobs != isOn => workspace with { NotifyBackgroundJobs = isOn },
            "notify-connections" when workspace.NotifyConnectionHealth != isOn => workspace with { NotifyConnectionHealth = isOn },
            "quiet-hours" when workspace.QuietHoursEnabled != isOn => workspace with { QuietHoursEnabled = isOn },
            _ => null,
        };
        if (nextWorkspace is null) { return; }
        await TrySetToggleVariableAsync(key, isOn);
        await Show(State with { Workspace = nextWorkspace });
    }

    private async Task<Friend[]?> TryReadTeamRosterAsync()
    {
        try { return Friends is { } friends ? await friends.List() : State.Workspace.TeamRoster; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "FriendsNeuron optional."); return State.Workspace.TeamRoster; }
    }

    private async Task<IReadOnlyList<Approval>> TryReadPendingApprovalsAsync()
    {
        try { return Approvals is { } approvals ? [.. await approvals.Pending()] : State.Workspace.PendingApprovals ?? []; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "ApprovalsNeuron optional."); return State.Workspace.PendingApprovals ?? []; }
    }

    private async Task<string[]> TryReadFriendOfferTokensAsync()
    {
        try { return [.. (await Offers.List()).Select(ToGrantToken).Distinct(StringComparer.OrdinalIgnoreCase)]; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IOffers optional."); return []; }
    }

    private async Task TryRevokeAllOffersAsync(string account)
    {
        try { await Offers.RevokeAll(account); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IOffers.RevokeAll optional."); }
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
