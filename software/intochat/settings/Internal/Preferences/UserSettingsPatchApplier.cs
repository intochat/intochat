using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Settings;

namespace IntoChat.Software.Settings.Internal.Preferences;

internal static class UserSettingsPatchApplier
{
    public static UserSettingsState ApplyPatch(UserSettingsState current, PreferencesPatch patch)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(patch);

        var nextDisplayName = string.IsNullOrWhiteSpace(patch.DisplayName) ? current.DisplayName : patch.DisplayName.Trim();
        var nextAssistantName = string.IsNullOrWhiteSpace(patch.AssistantName) ? current.AssistantName : patch.AssistantName.Trim();
        var nextDefaultModel = string.IsNullOrWhiteSpace(patch.DefaultModel) ? current.DefaultModel : patch.DefaultModel.Trim();
        var nextMode = patch.Appearance?.Mode is { } mode ? AppearanceSettingsMapping.Id(mode) : current.ThemeMode;
        var nextPreset = patch.Appearance?.Preset is { } preset ? AppearanceSettingsMapping.Id(preset) : current.StylePreset;
        var nextTone = patch.Appearance?.Tone is { } tone ? AppearanceSettingsMapping.Id(tone) : current.DesktopTone;
        var nextBarLayout = string.IsNullOrWhiteSpace(patch.Desktop?.BarLayout) ? current.BarLayout : SettingChoices.NormalizeBarLayout(patch.Desktop.BarLayout);

        return current with
        {
            DisplayName = nextDisplayName,
            Theme = ProjectTheme(nextMode, current.Theme),
            ThemeMode = nextMode,
            DefaultModel = nextDefaultModel,
            Roles = UpdateChatRole(current.Roles, patch.DefaultModel, nextDefaultModel),
            StylePreset = nextPreset,
            BarLayout = nextBarLayout,
            DesktopTone = nextTone,
            Language = string.IsNullOrWhiteSpace(patch.Locale?.Language) ? current.Language : patch.Locale.Language.Trim(),
            TimeZone = string.IsNullOrWhiteSpace(patch.Locale?.TimeZone) ? current.TimeZone : patch.Locale.TimeZone.Trim(),
            DateFormat = string.IsNullOrWhiteSpace(patch.Locale?.DateFormat) ? current.DateFormat : patch.Locale.DateFormat.Trim(),
            ArtCraftDefaultMode = NormalizeArtCraftMode(patch.ArtCraftDefaultMode, current.ArtCraftDefaultMode),
            Variables = MergeVariables(current.Variables, patch),
            AssistantName = nextAssistantName,
        };
    }

    public static RoleChoice[]? UpdateChatRole(RoleChoice[]? currentRoles, string? requestedDefaultModel, string nextDefaultModel)
    {
        if (string.IsNullOrWhiteSpace(requestedDefaultModel) || currentRoles is not { Length: > 0 }) { return currentRoles; }
        var normalized = KnownModels.Find(nextDefaultModel)?.Id ?? new ModelId(nextDefaultModel);
        var list = currentRoles.ToList();
        var chatIndex = list.FindIndex(entry => entry.Role == ModelRole.Medium);
        if (chatIndex < 0) { return currentRoles; }
        list[chatIndex] = new RoleChoice(ModelRole.Medium, normalized);
        return [.. list];
    }

    public static string NormalizeArtCraftMode(string? mode, string fallback) =>
        string.IsNullOrWhiteSpace(mode)
            ? fallback
            : mode.Trim().ToLowerInvariant() is "wasm-ui" or "mcp"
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

    public static UserSettingsChanged Changed(UserSettingsState next, UserSettingsState? previous = null)
    {
        var appearance = AppearanceSettingsMapping.From(next);
        return new(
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
            next.ArtCraftDefaultMode,
            next.AssistantName,
            previous is not null && !string.Equals(previous.AssistantName, next.AssistantName, StringComparison.Ordinal) ? previous.AssistantName : null,
            previous is not null && !string.Equals(previous.DisplayName, next.DisplayName, StringComparison.Ordinal) ? previous.DisplayName : null,
            appearance.Density,
            string.Equals(appearance.Motion, "reduced", StringComparison.OrdinalIgnoreCase));
    }

    private static UserVariableEntry[] MergeVariables(UserVariableEntry[]? currentVariables, PreferencesPatch patch)
    {
        var variables = (currentVariables ?? []).ToList();
        var changed = false;

        if (patch.Appearance is { } a)
        {
            changed |= UpsertVar(variables, AppearanceSettingsKeys.Accent, a.Accent);
            changed |= UpsertVar(variables, AppearanceSettingsKeys.Density, a.Density);
            changed |= UpsertVar(variables, AppearanceSettingsKeys.Radius, a.Radius);
            changed |= UpsertVar(variables, AppearanceSettingsKeys.Motion, a.Motion);
        }

        if (patch.Desktop is { } d)
        {
            if (d.ShowNotifications is { } showNotif) { changed |= UpsertVar(variables, DesktopShellPreferences.BarNotificationsKey, showNotif ? "true" : "false"); }
            if (d.ShowComputeMeter is { } showComp) { changed |= UpsertVar(variables, DesktopShellPreferences.BarComputeKey, showComp ? "true" : "false"); }
            if (d.ShowClock is { } showClock) { changed |= UpsertVar(variables, DesktopShellPreferences.BarClockKey, showClock ? "true" : "false"); }
        }

        if (patch.Variables is { Count: > 0 })
        {
            foreach (var (key, value) in patch.Variables)
            {
                if (!string.IsNullOrWhiteSpace(key) && value is not null) { changed |= UpsertVar(variables, key, value); }
            }
        }

        return changed ? [.. variables] : (currentVariables ?? []);
    }

    private static bool UpsertVar(List<UserVariableEntry> variables, string key, string? value)
    {
        if (value is null) { return false; }
        var allowedKey = UserSettingsKeyPolicy.EnsureAllowed(key);
        var trimmed = value.Trim();
        var idx = variables.FindIndex(entry => string.Equals(entry.Key, allowedKey, StringComparison.Ordinal));
        if (idx >= 0)
        {
            if (string.Equals(variables[idx].Value, trimmed, StringComparison.Ordinal)) { return false; }
            variables[idx] = new UserVariableEntry(allowedKey, trimmed);
            return true;
        }
        variables.Add(new UserVariableEntry(allowedKey, trimmed));
        return true;
    }
}
