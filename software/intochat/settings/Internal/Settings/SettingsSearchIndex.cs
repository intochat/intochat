using IntoChat.Software.Settings.Internal.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Settings.Sections.Ai;
using IntoChat.Software.Settings.Internal.Settings.Sections.Appearance;
using IntoChat.Software.Settings.Internal.Settings.Sections.Apps;
using IntoChat.Software.Settings.Internal.Settings.Sections.Connections;
using IntoChat.Software.Settings.Internal.Settings.Sections.Devices;
using IntoChat.Software.Settings.Internal.Settings.Sections.Workspace;

namespace IntoChat.Software.Settings.Internal.Settings;

internal static class SettingsSearchIndex
{
    public static IReadOnlyList<string> Pillars { get; } =
    [
        "General & Appearance",
        "AI & Connections",
        "System & Advanced",
    ];

    public static IReadOnlySet<string> AdvancedSectionIds { get; } =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "keys", "vault", "variables", "danger" };

    public static bool IsAdvancedSection(string? sectionId) =>
        !string.IsNullOrWhiteSpace(sectionId) && AdvancedSectionIds.Contains(sectionId);

    public static IReadOnlyList<SettingsSearchEntry> Entries { get; } =
    [
        new("general", "General", "profile display name appearance density compact comfortable spacious theme dark light auto language timezone date format", "os://window/settings?section=general", "sliders-horizontal", "General & Appearance"),
        new("desktop", "Desktop & Dock", "dock pinned apps bar widgets notifications clock background tone cream sand peat ink style preset density radius motion accent", "os://window/settings?section=desktop", "monitor", "General & Appearance"),
        new("companion", "Companion & Tray", "companion mascot ino sizzy yasya floating orb system tray start at login restore windows global hotkey shortcuts", "os://window/settings?section=companion", "sparkles", "General & Appearance"),
        new("devices", "Devices & Mesh", "devices pc laptop pairing enrollment consent sandbox gpu share nvidia mesh wireguard sovereign cloud update", "os://window/settings?section=devices", "laptop", "General & Appearance"),
        new("notifications", "Notifications", "alerts approvals finished tasks mentions quiet hours schedule", "os://window/settings?section=notifications", "bell", "General & Appearance"),
        new("keyboard", "Keyboard", "shortcuts hotkeys desktop conversation editor command palette", "os://window/settings?section=keyboard", "keyboard", "General & Appearance"),
        new("files", "Files", "storage drive local computer folder desktop mode synced folders conflict naming", "os://sheet/conflict", "folder", "General & Appearance"),
        new("models", "AI Models", "ai models roles chat think fast hear speak talk embed image providers ollama foundry lm studio claude gpt gemini openai anthropic google xai openrouter local inference reasoning effort voice persona default model web search brave tavily tool servers connected devices code sandbox", "os://window/settings?section=models", "sparkles", "AI & Connections"),
        new("connections", "Connections", "postgres salesforce google drive github slack integrations webhook oauth reconnect devices pc", "os://window/settings?section=connections", "plug", "AI & Connections"),
        new("apps", "Apps", "installed apps store link install permissions capabilities memory assistant", "os://sheet/install", "layout-grid", "AI & Connections"),
        new("team", "People & Team", "teammates roster owner member guest invite person permissions circles friends codes", "os://window/settings?section=team", "users", "AI & Connections"),
        new("billing", "Billing", "usage consumption credits balance auto top-up monthly spend limit payment invoices compute", "os://window/settings?section=billing", "credit-card", "AI & Connections"),
        new("keys", "API Keys", "personal api key secrets token encryption vault 1password vaultwarden anthropic openai openrouter xai grok groq mistral google brave tavily", "os://window/secure", "key-round", "System & Advanced"),
        new("vault", "Credentials & Vault", "vault secrets password manager 1password vaultwarden bitwarden credential store connect", "os://window/settings?section=vault", "key-round", "System & Advanced"),
        new("variables", "Environment & Secrets", "environment variables key value table sealed secret vault scope local workspace system", "os://window/settings?section=variables", "braces", "System & Advanced"),
        new("danger", "Reset & Archive", "export archive zip delete account reset workspace pause assistant resume assistant", "os://window/settings?section=danger", "triangle-alert", "System & Advanced"),
    ];

    public static string? TryResolveSectionStrict(string? rawSection)
    {
        if (string.IsNullOrWhiteSpace(rawSection)) { return null; }
        var token = rawSection.Contains(':', StringComparison.Ordinal)
            ? rawSection.Split(':', 2, StringSplitOptions.TrimEntries)[0]
            : rawSection.Trim();
        if (string.IsNullOrWhiteSpace(token)) { return null; }

        return token.ToLowerInvariant() switch
        {
            "appearance" or "account" or "profile" => "general",
            "devices" => "devices",
            "companion" or "tray" or "orb" => CompanionSection.SectionId,
            "compute" => "billing",
            "circles" or "friends" => "team",
            "modules" or "memory" => "apps",
            "vault" or "secrets" => VaultSection.SectionId,
            "archived" => "files",
            var s when Entries.Any(entry => entry.SectionId == s) => s,
            _ => null,
        };
    }

    public static string NormalizeSection(string? section) => TryResolveSectionStrict(section) ?? "general";

    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) { return Entries; }
        var q = query.Trim();
        return [.. Entries.Where(entry =>
            entry.SectionId.Contains(q, StringComparison.OrdinalIgnoreCase)
            || entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
            || entry.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase))];
    }
}