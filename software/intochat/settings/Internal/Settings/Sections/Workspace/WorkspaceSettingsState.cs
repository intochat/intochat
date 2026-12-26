using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Settings;
using System.Text.Json.Serialization;
using IntoChat.Sdk.Tools.Approvals;

namespace IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

internal sealed record WorkspacePrivacySettingsState(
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

    [JsonIgnore]
    public bool ValidVariablesInvariant => (Variables ?? []).All(static v => !string.IsNullOrWhiteSpace(v.Key));

    public WorkspacePrivacySettingsState HydrateFromUser(UserSettingsState? user)
    {
        if (user is null) { return this; }
        var vars = (user.Variables ?? []).Where(static v => !string.IsNullOrWhiteSpace(v.Key)).ToArray();
        return this with
        {
            DisplayName = string.IsNullOrWhiteSpace(user.DisplayName) ? DisplayName : user.DisplayName,
            DefaultModel = string.IsNullOrWhiteSpace(user.DefaultModel) ? DefaultModel : user.DefaultModel,
            StylePreset = string.IsNullOrWhiteSpace(user.StylePreset) ? StylePreset : SettingChoices.NormalizeStylePreset(user.StylePreset),
            TimeZone = string.IsNullOrWhiteSpace(user.TimeZone) ? TimeZone : user.TimeZone,
            Variables = vars,
            NotifyApprovals = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-approvals", NotifyApprovals),
            NotifyBackgroundJobs = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-jobs", NotifyBackgroundJobs),
            NotifyConnectionHealth = SettingsRules.ResolveStoredBool(vars, "settings.toggle.notify-connections", NotifyConnectionHealth),
            QuietHoursEnabled = SettingsRules.ResolveStoredBool(vars, "settings.toggle.quiet-hours", QuietHoursEnabled),
        };
    }

    public WorkspacePrivacySettingsState ApplyNotificationToggle(string key, bool isOn) => key switch
    {
        "notify-approvals" => this with { NotifyApprovals = isOn },
        "notify-jobs" => this with { NotifyBackgroundJobs = isOn },
        "notify-connections" => this with { NotifyConnectionHealth = isOn },
        "quiet-hours" => this with { QuietHoursEnabled = isOn },
        _ => this,
    };
}