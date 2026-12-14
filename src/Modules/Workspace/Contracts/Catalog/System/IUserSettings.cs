using DigitalBrain;
using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Apps;

public sealed record UserVariableEntry(string Key, string Value);

public sealed record RoleChoice(ModelRole Role, ModelId Model);

// A notification switch an earlier release stored on the settings. Nothing writes or reads it: the Settings app keeps its switches
// as settings.toggle.* variables. It and NewTabApp stay so stored settings keep deserializing.
public sealed record NotificationSetting(string Key, bool On);

// Theme is a read-compatible projection slot kept so brains written by older releases still deserialize. ThemeMode is
// the only writer now (UserSettingsNeuron derives Theme from it on every save); Settings and the shell never write Theme.
public sealed record UserSettingsState(
    string DisplayName,
    string Theme,
    string DefaultModel,
    UserVariableEntry[] Variables,
    string StylePreset = "warm-paper",
    string BarLayout = "floating-glass",
    string ThemeMode = "auto",
    string DesktopTone = "cream",
    string Language = "English",
    string TimeZone = "UTC",
    string DateFormat = "17 Oct 2026",
    string ArtCraftDefaultMode = "wasm-ui",
    RoleChoice[]? Roles = null,
    NotificationSetting[]? Notifications = null,
    string? NewTabApp = null)
{
    public const string ComposerSubmitLabelVariableKey = "ui.composer.submit-label";
    public const string XqcModeToggleVariableKey = "settings.toggle.xqc-mode";

    public UserSettingsState() : this("User", "dark", "", [], "warm-paper", "floating-glass", "auto", "cream", "English", "UTC", "17 Oct 2026", "wasm-ui", null, null, null) { }

    /// <summary>
    /// Declarative composer CTA label projected by C# settings/policy neurons so the Flutter shell renders
    /// whatever label the neuron specifies without hardcoded feature-specific flags in widget code.
    /// </summary>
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

            var xqcOn = (Variables ?? [])
                .FirstOrDefault(static v => string.Equals(v.Key, XqcModeToggleVariableKey, StringComparison.OrdinalIgnoreCase))
                ?.Value?.Trim();
            if (xqcOn is not null && (string.Equals(xqcOn, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(xqcOn, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(xqcOn, "on", StringComparison.OrdinalIgnoreCase)))
            {
                return "Start Megacoocking";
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

        if (role == ModelRole.Chat && !string.IsNullOrWhiteSpace(DefaultModel))
        {
            var trimmed = DefaultModel.Trim();
            return KnownModels.Find(trimmed)?.Id ?? new ModelId(trimmed);
        }

        return null;
    }
}

[DigitalBrain.Signal("os.settings.changed")]
public sealed record UserSettingsChanged(
    string DisplayName,
    string Theme,
    string DefaultModel,
    string StylePreset = "warm-paper",
    string BarLayout = "floating-glass",
    string ThemeMode = "auto",
    string DesktopTone = "cream",
    string Language = "English",
    string TimeZone = "UTC",
    string DateFormat = "17 Oct 2026",
    string ArtCraftDefaultMode = "wasm-ui") : DigitalBrain.Signal;

[NeuronAlias("os.settings", Formerly = ["ino.settings", "IntoChat.OS.Modules.Apps.IInoSettings"]), DefaultNeuronType("os.settings"), DefaultNeuronKey(DefaultKey)]
public interface IUserSettings
{
    const string DefaultKey = "settings";

    static string Key(BrainId brainId) => $"{brainId.Value}/settings";

    [DigitalBrain.Contracts.ReadOnlyCall]
    Task<UserSettingsState> Read();

    Task<UserSettingsState> Open(string section, string? item = null);

    Task<UserSettingsState> SetInference(string? model = null, float? temperature = null);

    Task<UserSettingsState> SetProfile(string displayName, string theme, string defaultModel);

    Task<UserSettingsState> SetUiIdentity(string stylePreset, string barLayout);

    /// <summary>Changes the dock layout alone; the style preset is left untouched.</summary>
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

    /// <summary>
    /// Applies a typed partial patch atomically in a single save and a single <see cref="UserSettingsChanged"/> broadcast.
    /// </summary>
    Task<UserSettingsState> Patch(PreferencesPatch patch);
}
