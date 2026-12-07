using System.Text.Json.Serialization;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Settings;

public sealed record SettingsSearchEntry(
    string SectionId,
    string Title,
    string Keywords,
    string ActionUri,
    string Icon = "settings",
    string Group = "Preferences");

/// <summary>
/// Declarative UI navigation and bounded section state for <see cref="SettingsApp"/>.
/// Owns navigation route (<see cref="Section"/>, <see cref="SubPage"/>, <see cref="Sheet"/>),
/// search filter, backstack history, transient status/rejection feedback, and the six bounded
/// section state slices hydrated lazily when their section is active.
/// </summary>
public sealed record SettingsAppState(
    string Title,
    string Status,
    string Section = "general",
    string? SubPage = null,
    string? Sheet = null,
    IReadOnlyList<string>? History = null,
    string SearchQuery = "")
{
    public const int MaxHistoryDepth = 20;

    [Id(40)]
    public bool HasUnsavedChanges { get; init; }

    [Id(41)]
    public string ActiveTransition { get; init; } = string.Empty;

    [Id(50)]
    public GeneralAppearanceState General { get; init; } = new();

    [Id(51)]
    public DevicesSettingsState Devices { get; init; } = new();

    [Id(52)]
    public ConnectionsSettingsState Connections { get; init; } = new();

    [Id(53)]
    public ModelsBillingSettingsState Models { get; init; } = new();

    [Id(54)]
    public WorkspacePrivacySettingsState Workspace { get; init; } = new();

    [Id(55)]
    public AppsSettingsState Apps { get; init; } = new();

    [JsonIgnore]
    public Rejected? LastRejection { get; init; }

    public SettingsAppState() : this("Settings", "Settings", "general", null, null, [], "") { }

    // ── Navigation Invariants ────────────────────────────────────────────────

    [Invariant("Active section is always one of the 13 canonical Settings sections."), JsonIgnore]
    public bool ValidSectionInvariant => SettingsApp.SearchIndex.Any(entry => entry.SectionId == Section);

    [Invariant("Navigation history never exceeds 20 entries."), JsonIgnore]
    public bool BoundedHistoryInvariant => (History?.Count ?? 0) <= MaxHistoryDepth;

    [Invariant("Navigation transition token remains valid."), JsonIgnore]
    public bool ValidTransitionInvariant => ViewTransition.IsValid(ActiveTransition);

    // ── Declarative Navigation Rules ─────────────────────────────────────────

    public Rule CanDepart(bool force = false) => Decision.Rule(
        "settings_unsaved_changes",
        (HasUnsavedChanges, Force: force),
        static x => x.HasUnsavedChanges && !x.Force,
        "Save or discard unsaved settings changes before leaving Settings.");

    [JsonIgnore]
    public bool CanGoBack => !string.IsNullOrEmpty(SubPage) || !string.IsNullOrEmpty(Sheet) || (History is { Count: > 0 });

    [JsonIgnore]
    public Rule CanReturnRule => Decision.Require(
        "can_go_back",
        this,
        static s => s.CanGoBack,
        "No previous settings page or sheet to return to.");

    public static Rule SupportedSectionRule(string? section) => Decision.Rule(
        "invalid_section",
        section,
        static s => TryResolveSectionStrict(s) is null,
        static s => $"Unknown settings section '{s ?? "(empty)"}'.");

    // ── Pure Navigation Commands ─────────────────────────────────────────────

    public SettingsAppState Navigate(
        [Sample("general", "models", "billing", "apps:ino")] string? section,
        [Sample("", "local-server")] string? subPage = null,
        [Sample("")] string? sheet = null,
        [Sample("")] string? searchQuery = null)
        => NavigateCore(section, subPage, sheet, searchQuery);

    public Decision<SettingsAppState> OpenSection(
        [Sample("connections", "invalid-section")] string? section,
        [Sample("")] string? subPage = null)
    {
        if (Decision.Check("open-section", SupportedSectionRule(section)) is { } rejected)
        {
            return rejected;
        }

        return Decision.Accept(NavigateCore(section, subPage, rawSheet: null, searchQuery: null));
    }

    public Decision<SettingsAppState> ReturnPrevious()
    {
        if (Decision.Check("go-back", CanReturnRule) is { } rejected)
        {
            return rejected;
        }

        return Decision.Accept(GoBack());
    }

    [IgnoreExplore]
    public SettingsAppState GoBack()
    {
        var history = (History ?? []).ToList();
        if (history.Count == 0)
        {
            return this with { Sheet = null, SubPage = null };
        }

        var last = history[^1];
        history.RemoveAt(history.Count - 1);
        var parts = last.Split('/', 2);
        var (section, subPage) = (parts[0], parts.Length > 1 ? parts[1] : null);
        return this with
        {
            Title = $"Settings · {section}",
            Status = $"Back to {section}" + (subPage != null ? $" / {subPage}" : ""),
            Section = section,
            SubPage = subPage,
            Sheet = null,
            History = history,
        };
    }

    public SettingsAppState Filter([Sample("", "Ollama")] string query)
        => this with
        {
            SearchQuery = query?.Trim() ?? string.Empty,
            Status = string.IsNullOrWhiteSpace(query)
                ? $"Showing all {SettingsApp.SearchIndex.Count} sections"
                : $"Filtered sections matching '{query.Trim()}'",
        };

    [IgnoreExplore]
    public SettingsAppState MarkUnsavedChanges(bool unsaved = true)
        => this with { HasUnsavedChanges = unsaved };

    [IgnoreExplore]
    public SettingsAppState ApplyArrival(SettingsNavArgs? args, string transition = ViewTransition.FadeThrough)
    {
        var normalizedTransition = ViewTransition.Normalize(transition);
        if (args is null)
        {
            return this with { ActiveTransition = normalizedTransition };
        }

        var rawSection = args.Section;
        var rawSubPage = args.SubPage;
        if (!string.IsNullOrWhiteSpace(rawSection)
            && rawSection.Contains('/', StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(rawSubPage))
        {
            var slashParts = rawSection.Split('/', 2, StringSplitOptions.TrimEntries);
            rawSection = slashParts[0];
            rawSubPage = slashParts.Length > 1 && !string.IsNullOrWhiteSpace(slashParts[1]) ? slashParts[1] : null;
        }

        var navigated = NavigateCore(rawSection, rawSubPage, args.Sheet, args.SearchQuery);
        return navigated with
        {
            ActiveTransition = normalizedTransition,
            SearchQuery = args.SearchQuery is not null ? args.SearchQuery.Trim() : navigated.SearchQuery,
        };
    }

    // ── Section Resolution & Search ──────────────────────────────────────────

    public static string? TryResolveSectionStrict(string? rawSection)
    {
        if (string.IsNullOrWhiteSpace(rawSection))
        {
            return null;
        }

        var token = rawSection.Contains(':', StringComparison.Ordinal)
            ? rawSection.Split(':', 2, StringSplitOptions.TrimEntries)[0]
            : rawSection.Trim();
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        return token.ToLowerInvariant() switch
        {
            "appearance" or "profile" or "account" or "devices" => "general",
            "compute" => "billing",
            "circles" or "friends" => "team",
            "modules" or "memory" => "apps",
            "vault" or "secrets" => "keys",
            "archived" => "files",
            var s when SettingsApp.SearchIndex.Any(entry => entry.SectionId == s) => s,
            _ => null,
        };
    }

    public static string NormalizeSection(string? section)
        => TryResolveSectionStrict(section) ?? "general";

    public static IReadOnlyList<SettingsSearchEntry> FilterSections(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return SettingsApp.SearchIndex;
        }

        var q = query.Trim();
        return
        [
            .. SettingsApp.SearchIndex.Where(entry =>
                entry.SectionId.Contains(q, StringComparison.OrdinalIgnoreCase)
                || entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || entry.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase)),
        ];
    }

    public override string ToString()
        => $"{Section}{(SubPage is null ? "" : "/" + SubPage)}{(Sheet is null ? "" : "#" + Sheet)}";

    private SettingsAppState NavigateCore(
        string? rawSection,
        string? rawSubPage,
        string? rawSheet,
        string? searchQuery)
    {
        if (!string.IsNullOrWhiteSpace(rawSection)
            && rawSection.Contains(':', StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(rawSubPage)
            && string.IsNullOrWhiteSpace(rawSheet))
        {
            var segments = rawSection.Split(':', 3, StringSplitOptions.TrimEntries);
            rawSection = segments[0];
            rawSubPage = segments.Length > 1 && !string.IsNullOrWhiteSpace(segments[1]) ? segments[1] : null;
            rawSheet = segments.Length > 2 && !string.IsNullOrWhiteSpace(segments[2]) ? segments[2] : null;
        }

        var requestedToken = rawSection?.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(rawSubPage) && requestedToken is "devices" or "account")
        {
            rawSubPage = "devices";
        }
        else if (string.IsNullOrWhiteSpace(rawSubPage) && requestedToken == "memory")
        {
            rawSubPage = "memory";
        }

        var targetSection = string.IsNullOrWhiteSpace(rawSection) ? Section : NormalizeSection(rawSection);
        var targetSubPage = string.IsNullOrWhiteSpace(rawSubPage) ? null : rawSubPage.Trim();
        var targetSheet = string.IsNullOrWhiteSpace(rawSheet) ? null : rawSheet.Trim();

        var history = (History ?? []).ToList();
        var currentPath = string.IsNullOrEmpty(SubPage) ? Section : $"{Section}/{SubPage}";
        var nextPath = string.IsNullOrEmpty(targetSubPage) ? targetSection : $"{targetSection}/{targetSubPage}";
        if (currentPath != nextPath && !string.IsNullOrEmpty(currentPath))
        {
            history.Add(currentPath);
            if (history.Count > MaxHistoryDepth)
            {
                history.RemoveAt(0);
            }
        }

        return this with
        {
            Title = $"Settings · {targetSection}",
            Status = $"Navigated to {targetSection}" + (targetSubPage != null ? $" / {targetSubPage}" : ""),
            Section = targetSection,
            SubPage = targetSubPage,
            Sheet = targetSheet,
            SearchQuery = string.IsNullOrEmpty(searchQuery) ? SearchQuery : searchQuery,
            History = history,
        };
    }
}
