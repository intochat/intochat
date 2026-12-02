using System.Globalization;
using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Settings;

/// <summary>
/// Pure stateless domain validation rules and formatting helpers shared across
/// <see cref="SettingsApp"/> and its 5 bounded-context sub-screens.
/// </summary>
public static class SettingsRules
{
    public const int MaxDisplayNameLength = 64;
    public const long MinMonthlyBudgetMicros = 1_000_000L;       // $1.00
    public const long MaxMonthlyBudgetMicros = 10_000_000_000L;  // $10,000.00

    public const string DefaultMunclyCrmUrl = "https://mcpdemo-crm.munc.ly";
    public const string MunclyMcpServerName = "muncly-crm";
    public const string FriendGrantsVariable = "settings.friend-connection-grants";

    public static readonly string[] SupportedThemes = ["dark", "light"];
    public static readonly string[] SupportedThemeModes = ["auto", "dark", "light"];
    public static readonly string[] SupportedStylePresets =
    [
        "fluent-acrylic", "spatial-glass", "cyber-synaptic", "warm-paper", "midnight", "nordic",
    ];
    public static readonly string[] SupportedBarLayouts =
    [
        "floating-glass", "compact-pill", "classic-bottom", "split-top-dock",
    ];
    public static readonly string[] SupportedDesktopTones = ["cream", "sand", "peat", "ink"];

    public static Rule ValidDisplayNameRule(string? displayName) => Decision.Rule(
        "invalid_display_name",
        displayName,
        static name => name is not null && (string.IsNullOrWhiteSpace(name) || name.Trim().Length > MaxDisplayNameLength),
        $"Display name must be non-empty and at most {MaxDisplayNameLength} characters.");

    public static Rule ValidThemeRule(string? theme) => Decision.Rule(
        "invalid_theme",
        theme,
        static t => t is not null && !SupportedThemes.Contains(t.Trim().ToLowerInvariant(), StringComparer.Ordinal),
        "Theme must be 'dark' or 'light'.");

    public static Rule ValidThemeModeRule(string? themeMode) => Decision.Rule(
        "invalid_theme_mode",
        themeMode,
        static m => m is not null && !SupportedThemeModes.Contains(m.Trim().ToLowerInvariant(), StringComparer.Ordinal),
        "Theme mode must be 'auto', 'dark', or 'light'.");

    public static Rule ValidStylePresetRule(string? stylePreset) => Decision.Rule(
        "invalid_style_preset",
        stylePreset,
        static p => p is not null && !SupportedStylePresets.Contains(p.Trim().ToLowerInvariant(), StringComparer.Ordinal),
        "Unsupported UI style preset.");

    public static Rule ValidBarLayoutRule(string? barLayout) => Decision.Rule(
        "invalid_bar_layout",
        barLayout,
        static b => b is not null && !SupportedBarLayouts.Contains(b.Trim().ToLowerInvariant(), StringComparer.Ordinal),
        "Unsupported OS bar layout.");

    public static Rule ValidDesktopToneRule(string? desktopTone) => Decision.Rule(
        "invalid_desktop_tone",
        desktopTone,
        static tone => tone is not null && !SupportedDesktopTones.Contains(tone.Trim().ToLowerInvariant(), StringComparer.Ordinal),
        "Desktop tone must be 'cream', 'sand', 'peat', or 'ink'.");

    public static Rule ValidateBudget(long monthlyBudgetMicros) => Decision.Rule(
        "valid_monthly_budget",
        monthlyBudgetMicros,
        static b => b < MinMonthlyBudgetMicros || b > MaxMonthlyBudgetMicros,
        static b => $"Monthly compute cap must be between $1.00 and $10,000.00 (received {b} micro-credits).");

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
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Not set";
        }

        return IsSecretKey(key) ? "Configured" : value;
    }

    public static string FormatUsd(long micros)
        => (micros / 1_000_000.0).ToString("$0.00", CultureInfo.InvariantCulture);

    public static string NormalizeConnectionSlug(string? rawSlug, string fallback = "main")
    {
        if (string.IsNullOrWhiteSpace(rawSlug))
        {
            return fallback;
        }

        var trimmed = rawSlug.Trim().Trim('/');
        var slash = trimmed.LastIndexOf('/');
        if (slash >= 0 && slash < trimmed.Length - 1)
        {
            trimmed = trimmed[(slash + 1)..];
        }

        var chars = trimmed.Where(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.').ToArray();
        return chars.Length > 0 ? new string(chars).ToLowerInvariant() : fallback;
    }

    public static string? NormalizeGitHubRepository(string? rawRepository)
    {
        if (string.IsNullOrWhiteSpace(rawRepository))
        {
            return null;
        }

        var trimmed = rawRepository.Trim();
        if (trimmed.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["https://github.com/".Length..];
        }
        else if (trimmed.StartsWith("http://github.com/", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["http://github.com/".Length..];
        }

        trimmed = trimmed.Trim('/');
        if (trimmed.EndsWith(".git", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 4)
        {
            trimmed = trimmed[..^4];
        }

        var parts = trimmed.Split('/');
        if (parts.Length != 2)
        {
            return null;
        }

        var owner = parts[0].Trim();
        var repo = parts[1].Trim();
        if (string.IsNullOrWhiteSpace(owner)
            || string.IsNullOrWhiteSpace(repo)
            || !IsValidRepoSegment(owner)
            || !IsValidRepoSegment(repo))
        {
            return null;
        }

        return $"{owner}/{repo}";

        static bool IsValidRepoSegment(string segment)
            => segment.Any(char.IsLetterOrDigit)
                && segment.All(static ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.');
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
    {
        if (value.Length is 0 or > 32)
        {
            return false;
        }

        if (!char.IsAsciiLetterLower(value[0]) && !char.IsAsciiDigit(value[0]))
        {
            return false;
        }

        for (var i = 1; i < value.Length; i++)
        {
            var c = value[i];
            if (!char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllowedMcpServerUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)
            || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps
            || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
    }
}
