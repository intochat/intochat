using Orleans.Concurrency;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using Orleans;

namespace IntoChat.Sdk.Settings;

[GenerateSerializer, Alias("os.settings.var")]
public sealed record UserVariableEntry([property: Id(0)] string Key, [property: Id(1)] string Value);

[GenerateSerializer, Alias("os.settings.role-choice")]
public sealed record RoleChoice([property: Id(0)] ModelRole Role, [property: Id(1)] ModelId Model);

[GenerateSerializer, Alias("os.settings.notification")]
public sealed record NotificationSetting([property: Id(0)] string Key, [property: Id(1)] bool On);

[GenerateSerializer, Alias("os.settings.state")]
public sealed record UserSettingsState(
    [property: Id(0)] string DisplayName,
    [property: Id(1)] string Theme,
    [property: Id(2)] string DefaultModel,
    [property: Id(3)] UserVariableEntry[] Variables,
    [property: Id(4)] string StylePreset = "warm-paper",
    [property: Id(5)] string BarLayout = "floating-glass",
    [property: Id(6)] string ThemeMode = "auto",
    [property: Id(7)] string DesktopTone = "cream",
    [property: Id(8)] string Language = "English",
    [property: Id(9)] string TimeZone = "UTC",
    [property: Id(10)] string DateFormat = "17 Oct 2026",
    [property: Id(11)] string ArtCraftDefaultMode = "wasm-ui",
    [property: Id(12)] RoleChoice[]? Roles = null,
    [property: Id(13)] NotificationSetting[]? Notifications = null,
    [property: Id(14)] string? NewTabApp = null,
    [property: Id(15)] string AssistantName = "Ino",
    [property: Id(16)] Dictionary<string, PendingSettingChange>? PendingChanges = null,
    [property: Id(17)] bool OnboardingCompleted = false)
{
    public const string ComposerSubmitLabelVariableKey = "ui.composer.submit-label";

    public UserSettingsState() : this("User", "dark", "", [], "warm-paper", "floating-glass", "auto", "cream", "English", "UTC", "17 Oct 2026", "wasm-ui", null, null, null, "Ino", null, false) { }

    public string? ComposerSubmitLabel
    {
        get
        {
            var explicitLabel = (Variables ?? [])
                .FirstOrDefault(static v => string.Equals(v.Key, ComposerSubmitLabelVariableKey, StringComparison.OrdinalIgnoreCase))
                ?.Value?.Trim();
            if (!string.IsNullOrEmpty(explicitLabel))
            {
                return explicitLabel;
            }

            return null;
        }
    }

    public ModelId? RoleOf(ModelRole role)
    {
        if (Roles is { Length: > 0 })
        {
            foreach (var choice in Roles)
            {
                if (choice.Role == role && !string.IsNullOrWhiteSpace(choice.Model.Value))
                {
                    return KnownModels.Find(choice.Model.Value)?.Id ?? new ModelId(choice.Model.Value.Trim());
                }
            }
        }

        if (role == ModelRole.Medium && !string.IsNullOrWhiteSpace(DefaultModel))
        {
            var trimmed = DefaultModel.Trim();
            return KnownModels.Find(trimmed)?.Id ?? new ModelId(trimmed);
        }

        return null;
    }
}

[GenerateSerializer, Alias("os.settings.changed")]
[IntoChat.Signal("os.settings.changed")]
public sealed record UserSettingsChanged(
    [property: Id(0)] string DisplayName,
    [property: Id(1)] string Theme,
    [property: Id(2)] string DefaultModel,
    [property: Id(3)] string StylePreset = "warm-paper",
    [property: Id(4)] string BarLayout = "floating-glass",
    [property: Id(5)] string ThemeMode = "auto",
    [property: Id(6)] string DesktopTone = "cream",
    [property: Id(7)] string Language = "English",
    [property: Id(8)] string TimeZone = "UTC",
    [property: Id(9)] string DateFormat = "17 Oct 2026",
    [property: Id(10)] string ArtCraftDefaultMode = "wasm-ui",
    [property: Id(11)] string AssistantName = "Ino",
    [property: Id(12)] string? PreviousAssistantName = null,
    [property: Id(13)] string? PreviousDisplayName = null,
    [property: Id(14)] string Density = "comfortable",
    [property: Id(15)] bool ReducedMotion = false) : DigitalBrain.Signal;

[GenerateSerializer, Alias("os.settings.pending-change")]
public sealed record PendingSettingChange(
    [property: Id(0)] string ChangeId,
    [property: Id(1)] string RequestedBy,
    [property: Id(2)] string ActorKind,
    [property: Id(3)] PreferencesPatch Patch,
    [property: Id(4)] DateTimeOffset RequestedAtUtc);

[GenerateSerializer, Alias("os.settings.change-outcome")]
public sealed record SettingChangeOutcome(
    [property: Id(0)] bool Applied,
    [property: Id(1)] bool AwaitingConfirmation,
    [property: Id(2)] string? ConfirmationId,
    [property: Id(3)] UserSettingsState State);

[GenerateSerializer, Alias("os.settings.change-requested")]
[IntoChat.Signal("os.settings.change-requested")]
public sealed record SettingsChangeRequested(
    [property: Id(0)] string ChangeId,
    [property: Id(1)] string ActorKind,
    [property: Id(2)] string ActorName,
    [property: Id(3)] PreferencesPatch Patch,
    [property: Id(4)] string Summary) : DigitalBrain.Signal;

[NeuronAlias("os.settings", Formerly = ["ino.settings", "IntoChat.Modules.Apps.IInoSettings"]), DefaultNeuronType("os.settings"), DefaultNeuronKey(DefaultKey)]
public interface IUserSettings : IGrainWithStringKey
{
    const string DefaultKey = "settings";

    static string Key(BrainId brainId) => $"{brainId.Value}/settings";

    [ReadOnly]
    Task<UserSettingsState> Read();

    Task<SettingChangeOutcome> RequestOrApplyPatch(PreferencesPatch patch, string? confirmationId = null, CancellationToken ct = default);

    Task<UserSettingsState?> ApplyPendingChange(string changeId, CancellationToken ct = default);

    Task<bool> RejectPendingChange(string changeId, CancellationToken ct = default);

    Task<UserSettingsState> Open(string section, string? item = null);

    Task<UserSettingsState> SetInference(string? model = null, float? temperature = null);

    Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel);

    Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout);

    Task<UserSettingsState> SetBarLayout(string barLayout);

    Task<UserSettingsState> SetPreferences(
        string? themeMode = null,
        string? desktopTone = null,
        string? language = null,
        string? timeZone = null,
        string? dateFormat = null,
        string? artCraftDefaultMode = null);

    Task<UserSettingsState> SetVariable(string key, string value);

    Task<UserSettingsState> SetRole(ModelRole role, ModelId model);

    Task<UserSettingsState> Patch(PreferencesPatch patch);

    Task<UserSettingsState> SetOnboardingCompleted(bool completed = true);
}
