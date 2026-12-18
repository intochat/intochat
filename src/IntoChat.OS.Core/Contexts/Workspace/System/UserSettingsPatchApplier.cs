using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Modules.Apps;

/// <summary>
/// Pure state-transition helper for <see cref="UserSettingsNeuron"/> so the grain wrapper stays concise and testable.
/// </summary>
internal static class UserSettingsPatchApplier
{
    public static UserSettingsState ApplyPatch(UserSettingsState current, PreferencesPatch patch)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(patch);

        var nextDisplayName = string.IsNullOrWhiteSpace(patch.DisplayName) ? current.DisplayName : patch.DisplayName.Trim();
        var nextDefaultModel = string.IsNullOrWhiteSpace(patch.DefaultModel) ? current.DefaultModel : patch.DefaultModel.Trim();
        var nextRoles = UpdateChatRole(current.Roles, patch.DefaultModel, nextDefaultModel);

        var nextMode = patch.Appearance?.Mode is { } mode
            ? AppearanceSettingsMapping.Id(mode)
            : current.ThemeMode;
        var nextPreset = patch.Appearance?.Preset is { } preset
            ? AppearanceSettingsMapping.Id(preset)
            : current.StylePreset;
        var nextTone = patch.Appearance?.Tone is { } tone
            ? AppearanceSettingsMapping.Id(tone)
            : current.DesktopTone;

        var nextBarLayout = string.IsNullOrWhiteSpace(patch.Desktop?.BarLayout)
            ? current.BarLayout
            : SettingChoices.NormalizeBarLayout(patch.Desktop.BarLayout);

        var nextLanguage = string.IsNullOrWhiteSpace(patch.Locale?.Language) ? current.Language : patch.Locale.Language.Trim();
        var nextTimeZone = string.IsNullOrWhiteSpace(patch.Locale?.TimeZone) ? current.TimeZone : patch.Locale.TimeZone.Trim();
        var nextDateFormat = string.IsNullOrWhiteSpace(patch.Locale?.DateFormat) ? current.DateFormat : patch.Locale.DateFormat.Trim();

        var nextArtCraftMode = NormalizeArtCraftMode(patch.ArtCraftDefaultMode, current.ArtCraftDefaultMode);

        var variables = (current.Variables ?? []).ToList();
        var variablesChanged = false;

        void UpsertVar(string key, string? value)
        {
            if (value is null) { return; }
            var allowedKey = UserSettingsKeyPolicy.EnsureAllowed(key);
            var trimmed = value.Trim();
            var idx = variables.FindIndex(entry => string.Equals(entry.Key, allowedKey, StringComparison.Ordinal));
            if (idx >= 0)
            {
                if (!string.Equals(variables[idx].Value, trimmed, StringComparison.Ordinal))
                {
                    variables[idx] = new UserVariableEntry(allowedKey, trimmed);
                    variablesChanged = true;
                }
            }
            else
            {
                variables.Add(new UserVariableEntry(allowedKey, trimmed));
                variablesChanged = true;
            }
        }

        if (patch.Appearance is { } a)
        {
            UpsertVar(AppearanceSettingsKeys.Accent, a.Accent);
            UpsertVar(AppearanceSettingsKeys.Density, a.Density);
            UpsertVar(AppearanceSettingsKeys.Radius, a.Radius);
            UpsertVar(AppearanceSettingsKeys.Motion, a.Motion);
        }

        if (patch.Desktop is { } d)
        {
            if (d.ShowNotifications is { } showNotif) { UpsertVar(DesktopShellPreferences.BarNotificationsKey, showNotif ? "true" : "false"); }
            if (d.ShowComputeMeter is { } showComp) { UpsertVar(DesktopShellPreferences.BarComputeKey, showComp ? "true" : "false"); }
            if (d.ShowClock is { } showClock) { UpsertVar(DesktopShellPreferences.BarClockKey, showClock ? "true" : "false"); }
        }

        if (patch.Variables is { Count: > 0 })
        {
            foreach (var (key, value) in patch.Variables)
            {
                if (!string.IsNullOrWhiteSpace(key) && value is not null)
                {
                    UpsertVar(key, value);
                }
            }
        }

        return current with
        {
            DisplayName = nextDisplayName,
            Theme = ProjectTheme(nextMode, current.Theme),
            ThemeMode = nextMode,
            DefaultModel = nextDefaultModel,
            Roles = nextRoles,
            StylePreset = nextPreset,
            BarLayout = nextBarLayout,
            DesktopTone = nextTone,
            Language = nextLanguage,
            TimeZone = nextTimeZone,
            DateFormat = nextDateFormat,
            ArtCraftDefaultMode = nextArtCraftMode,
            Variables = variablesChanged ? [.. variables] : (current.Variables ?? []),
        };
    }

    public static RoleChoice[]? UpdateChatRole(RoleChoice[]? currentRoles, string? requestedDefaultModel, string nextDefaultModel)
    {
        if (string.IsNullOrWhiteSpace(requestedDefaultModel) || currentRoles is not { Length: > 0 })
        {
            return currentRoles;
        }

        var normalized = KnownModels.Find(nextDefaultModel)?.Id ?? new ModelId(nextDefaultModel);
        var list = currentRoles.ToList();
        var chatIndex = list.FindIndex(entry => entry.Role == ModelRole.Chat);
        if (chatIndex < 0)
        {
            return currentRoles;
        }

        list[chatIndex] = new RoleChoice(ModelRole.Chat, normalized);
        return [.. list];
    }

    public static string NormalizeArtCraftMode(string? mode, string fallback) =>
        string.IsNullOrWhiteSpace(mode)
            ? fallback
            : mode.Trim().ToLowerInvariant() is ArtCraftEngineRunner.WasmUiMode or ArtCraftEngineRunner.McpMode
                ? mode.Trim().ToLowerInvariant()
                : fallback;

    public static string NormalizeMode(string? mode, string fallback) => mode?.Trim().ToLowerInvariant() switch
    {
        "auto" => "auto",
        "light" => "light",
        "dark" => "dark",
        _ => fallback,
    };

    public static string ProjectTheme(string themeMode, string fallback) => themeMode switch
    {
        "light" => "light",
        "dark" => "dark",
        _ => string.IsNullOrWhiteSpace(fallback) ? "dark" : fallback,
    };

    public static UserSettingsChanged Changed(UserSettingsState next) => new(
        next.DisplayName,
        next.Theme,
        next.DefaultModel,
        next.StylePreset,
        next.BarLayout,
        next.ThemeMode,
        next.DesktopTone,
        next.Language,
        next.TimeZone,
        next.DateFormat,
        next.ArtCraftDefaultMode);
}
