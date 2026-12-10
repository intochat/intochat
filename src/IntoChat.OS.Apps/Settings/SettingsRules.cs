using System.Globalization;
using DigitalBrain.Rules;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Compute;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Pure stateless domain validation rules and formatting helpers shared across
/// <see cref="SettingsApp"/> and its 5 bounded-context sub-screens.
/// </summary>
public static class SettingsRules
{
    public const int MaxDisplayNameLength = 64;

    public const string DefaultMunclyCrmUrl = "https://mcpdemo-crm.munc.ly";
    public const string MunclyMcpServerName = "muncly-crm";
    public const string FriendGrantsVariable = "settings.friend-connection-grants";

    public static readonly string[] SupportedThemes = ["dark", "light"];
    public static readonly string[] SupportedThemeModes = SettingChoices.ThemeModeIds;
    public static readonly string[] SupportedStylePresets = SettingChoices.StylePresetIds;
    public static readonly string[] SupportedBarLayouts = SettingChoices.BarLayoutIds;
    public static readonly string[] SupportedDesktopTones = SettingChoices.DesktopToneIds;

    public static Rule ValidDisplayNameRule(string? displayName) => Decision.Rule(
        "invalid_display_name",
        displayName,
        static name => name is not null && (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxDisplayNameLength),
        $"Display name must be non-empty and at most {MaxDisplayNameLength} characters.");

    public static Rule ValidThemeRule(string? theme) => ChoiceRule("invalid_theme", theme, SupportedThemes, "Theme must be 'dark' or 'light'.");
    public static Rule ValidThemeModeRule(string? themeMode) => ChoiceRule("invalid_theme_mode", themeMode, SupportedThemeModes, "Theme mode must be 'auto', 'dark', or 'light'.");
    public static Rule ValidStylePresetRule(string? stylePreset) => ChoiceRule("invalid_style_preset", stylePreset, SupportedStylePresets, "Unsupported UI style preset.");
    public static Rule ValidBarLayoutRule(string? barLayout) => ChoiceRule("invalid_bar_layout", barLayout, SupportedBarLayouts, "Unsupported OS bar layout.");
    public static Rule ValidDesktopToneRule(string? desktopTone) => ChoiceRule("invalid_desktop_tone", desktopTone, SupportedDesktopTones, "Desktop tone must be 'cream', 'sand', 'peat', or 'ink'.");

    private static Rule ChoiceRule(string code, string? value, string[] allowed, string message)
        => Decision.Rule(code, (Value: value, Allowed: allowed), static x => x.Value is not null && !x.Allowed.Contains(x.Value.Trim().ToLowerInvariant(), StringComparer.Ordinal), message);

    // Zero is the "inherit the deployment cap" choice; any other value must be a usable cap.
    public static Rule ValidateBudget(long monthlyBudgetMicros) => Decision.Rule(
        "valid_monthly_budget",
        monthlyBudgetMicros,
        static b => b != 0 && (b < ComputeLimits.MinMonthlyBudgetMicros || b > ComputeLimits.MaxMonthlyBudgetMicros),
        BudgetMessage);

    private static string BudgetMessage(long monthlyBudgetMicros)
        => $"Monthly compute cap must be $0.00 (inherit the deployment cap) or between "
            + $"{FormatUsd(ComputeLimits.MinMonthlyBudgetMicros)} and {FormatUsd(ComputeLimits.MaxMonthlyBudgetMicros)} "
            + $"(received {monthlyBudgetMicros} micro-credits).";

    public static Rule ValidateVariableKey(string? key) => Decision.Rule(
        "variable_key_required",
        key,
        static k => string.IsNullOrWhiteSpace(k) || k.Trim().Any(char.IsWhiteSpace),
        "Variable key must be a non-empty identifier without whitespace.");

    public static Rule ValidateConnectionKey(string? connectionKey) => Decision.Rule(
        "invalid_connection_key",
        connectionKey,
        static k => string.IsNullOrWhiteSpace(k),
        "Connection key cannot be empty.");

    public static Rule ValidateGitHubRepositoryRule(string? repository) => Decision.Rule(
        "invalid_github_repository",
        repository,
        static r => NormalizeGitHubRepository(r) is null,
        "GitHub repository must be formatted as 'owner/repo'.");

    public static Rule ValidateMcpServerNameRule(string? name) => Decision.Rule(
        "invalid_mcp_server_name",
        name,
        static n => string.IsNullOrWhiteSpace(n) || !IsValidMcpServerName(n.Trim().ToLowerInvariant()),
        "MCP server name must match ^[a-z0-9][a-z0-9-]{0,31}$.");

    public static Rule ValidateMcpServerUrlRule(string? url) => Decision.Rule(
        "invalid_mcp_server_url",
        url,
        static u => !IsAllowedMcpServerUrl(u),
        "MCP server URL must be an absolute https URL (http is allowed only for loopback) without credentials.");

    public static Rule ValidateSearxngUrlRule(string? url) => Decision.Rule(
        "invalid_searxng_url",
        url,
        static u => !string.IsNullOrWhiteSpace(u) && (!Uri.TryCreate(u.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")),
        "SearXNG URL must be an absolute http or https URL.");

    public static Rule HasPortableArchiveRule(string? provided, string? cached) => Decision.Rule(
        "archive_required",
        (Provided: provided, Cached: cached),
        static x => string.IsNullOrWhiteSpace(x.Provided) && string.IsNullOrWhiteSpace(x.Cached),
        "No portable brain archive JSON provided to import.");

    public static Rule MemoryForgetConfirmationRule(string? confirmation) => Decision.Require(
        "memory_forget_confirmation",
        confirmation,
        static c => string.Equals(c?.Trim(), "forget", StringComparison.Ordinal),
        "Type \"forget\" to confirm clearing all memories.");

    public static Rule MemorySubjectRequiredRule(string? subject) => Decision.Require(
        "memory_subject_required",
        subject,
        static s => !string.IsNullOrWhiteSpace(s),
        "A subject is required for a memory item.");

    public static Rule MemoryTextRequiredRule(string? text) => Decision.Require(
        "memory_text_required",
        text,
        static t => !string.IsNullOrWhiteSpace(t),
        "Rule or fact text cannot be empty.");

    public static Rule InstallLinkUrlRule(string? url) => Decision.Require(
        "invalid_install_link",
        url,
        static u => !string.IsNullOrWhiteSpace(u)
            && Uri.TryCreate(u.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps,
        "Smart App link must be a valid https:// URL.");

    public static Rule SheetResetConfirmationRule(string? confirmation) => Decision.Require(
        "confirm_brain_reset",
        confirmation,
        static c => string.Equals(c?.Trim(), "RESET", StringComparison.Ordinal),
        "Type \"RESET\" to confirm resetting this brain.");

    public static bool IsSecretKey(string key) =>
        key.EndsWith("_KEY", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_SECRET", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_TOKEN", StringComparison.OrdinalIgnoreCase)
        || key.EndsWith("_PASSWORD", StringComparison.OrdinalIgnoreCase);

    public static string RedactSecretDisplay(string key, string value)
        => string.IsNullOrWhiteSpace(value) ? "Not set" : IsSecretKey(key) ? "Configured" : value;

    public static string FormatUsd(long micros) => (micros / 1_000_000.0).ToString("$0.00", CultureInfo.InvariantCulture);

    public static string NormalizeConnectionSlug(string? rawSlug, string fallback = "main")
    {
        if (string.IsNullOrWhiteSpace(rawSlug)) { return fallback; }
        var trimmed = rawSlug.Trim().Trim('/');
        var slash = trimmed.LastIndexOf('/');
        if (slash >= 0 && slash < trimmed.Length - 1) { trimmed = trimmed[(slash + 1)..]; }
        var chars = trimmed.Where(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.').ToArray();
        return chars.Length > 0 ? new string(chars).ToLowerInvariant() : fallback;
    }

    public static string? NormalizeGitHubRepository(string? rawRepository)
    {
        if (string.IsNullOrWhiteSpace(rawRepository)) { return null; }
        var trimmed = rawRepository.Trim();
        if (trimmed.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) { trimmed = trimmed["https://github.com/".Length..]; }
        else if (trimmed.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase)) { trimmed = trimmed["http://github.com/".Length..]; }
        trimmed = trimmed.Trim('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4) { trimmed = trimmed[..^4]; }

        var parts = trimmed.Split('/');
        if (parts.Length != 2) { return null; }
        var (owner, repo) = (parts[0].Trim(), parts[1].Trim());
        return IsValidRepoSegment(owner) && IsValidRepoSegment(repo) ? $"{owner}/{repo}" : null;

        static bool IsValidRepoSegment(string s) => !string.IsNullOrWhiteSpace(s) && s.Any(char.IsLetterOrDigit) && s.All(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.');
    }

    public static bool ResolveStoredBool(IReadOnlyList<UserVariableEntry>? variables, string key, bool fallback)
    {
        var raw = (variables ?? []).FirstOrDefault(v => string.Equals(v.Key, key, StringComparison.Ordinal))?.Value;
        return bool.TryParse(raw?.Trim(), out var parsed) ? parsed : fallback;
    }

    public static UserVariableEntry[] UpsertVariableEntry(IReadOnlyList<UserVariableEntry>? existing, string key, string value)
    {
        var list = (existing ?? []).ToList();
        var idx = list.FindIndex(v => string.Equals(v.Key, key, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
        {
            list[idx] = new UserVariableEntry(key, value);
        }
        else
        {
            list.Add(new UserVariableEntry(key, value));
        }

        return [.. list];
    }

    public static bool IsManaged(IReadOnlyList<UserVariableEntry>? variables, string key)
        => ManagedControls(variables).Contains(key, StringComparer.Ordinal);

    // The control keys a brain admin locked through SETTINGS_MANAGED.
    public static string[] ManagedControls(IReadOnlyList<UserVariableEntry>? variables)
        => (variables ?? []).FirstOrDefault(v => string.Equals(v.Key, SettingsControls.ManagedVariable, StringComparison.OrdinalIgnoreCase)) is { Value: { } value }
            ? value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];

    public static Rejected ManagedRejection(string operation)
        => new(operation, ["settings_managed"], ["This setting is managed by your brain admin."]);

    private static bool IsValidMcpServerName(string value)
        => value.Length is > 0 and <= 32
            && (char.IsAsciiLetterLower(value[0]) || char.IsAsciiDigit(value[0]))
            && value.Skip(1).All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');

    private static bool IsAllowedMcpServerUrl(string? raw)
        => !string.IsNullOrWhiteSpace(raw)
            && Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            && string.IsNullOrEmpty(uri.UserInfo)
            && !string.IsNullOrWhiteSpace(uri.Host)
            && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback));
}
