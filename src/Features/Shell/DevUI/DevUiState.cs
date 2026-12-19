using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Rules;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.DevUI;

[Signal("devui.open")]
public sealed record DevUiOpen(
    string? Path = null,
    string? Section = null,
    string? View = null,
    string? GrainFilter = null,
    string? BaseUrl = null,
    string? Input = null) : Signal;

[Signal("devui.select-section")]
public sealed record DevUiSelectSection(string? Section = null) : Signal;

[Signal("devui.filter-grain")]
public sealed record DevUiFilterGrain(string? GrainFilter = null) : Signal;

[Signal("devui.clear-filter")]
public sealed record DevUiClearFilter : Signal;

[Signal("devui.reload")]
public sealed record DevUiReload : Signal;

public sealed record DevUiAppState(
    string DashboardBase,
    string Section,
    string? GrainFilter,
    bool NavigationLocked,
    int ReloadRevision,
    string LastTransition,
    string Status)
{
    public const string DefaultRuntimeBase = DevUiRouteParser.DefaultRuntimeBase;
    public const string DefaultOrleansBase = DevUiRouteParser.DefaultOrleansBase;

    public static readonly string[] SupportedSections = ["runtime", "overview", "grains", "silos", "reminders"];

    public DevUiAppState()
        : this(DefaultRuntimeBase, "runtime", null, false, 0, ViewTransition.None, "DevUI Operator Console · Runtime")
    {
    }

    [Invariant("DashboardBase is always /devui/, /orleans, or a valid http/https endpoint."), JsonIgnore]
    public bool ValidDashboardBaseInvariant => IsValidDashboardBase(DashboardBase);

    [Invariant("Section is always one of runtime, overview, grains, silos, or reminders."), JsonIgnore]
    public bool ValidSectionInvariant => SupportedSections.Contains(Section, StringComparer.Ordinal);

    [Invariant("GrainFilter, when set, is a safe type token and only active on the grains view."), JsonIgnore]
    public bool ValidGrainFilterInvariant =>
        GrainFilter is null || (string.Equals(Section, "grains", StringComparison.Ordinal) && IsValidGrainFilter(GrainFilter));

    [Invariant("ReloadRevision stays within bounded toggle range [0, 1]."), JsonIgnore]
    public bool BoundedReloadInvariant => ReloadRevision is 0 or 1;

    [Invariant("LastTransition is always a canonical ViewTransition token."), JsonIgnore]
    public bool ValidTransitionInvariant => ViewTransition.IsValid(LastTransition);

    [JsonIgnore]
    public string CurrentUrl
    {
        get
        {
            if (string.Equals(Section, "runtime", StringComparison.Ordinal))
            {
                var baseUrl = DevUiRouteParser.IsOrleansPath(DashboardBase)
                    ? DefaultRuntimeBase
                    : DevUiRouteParser.NormalizeDashboardBaseOrFallback(DashboardBase, DefaultRuntimeBase);
                return ReloadRevision == 0 ? baseUrl : $"{baseUrl}?r={ReloadRevision}";
            }

            var orleansBase = DevUiRouteParser.IsRuntimePath(DashboardBase)
                ? DefaultOrleansBase
                : DevUiRouteParser.NormalizeDashboardBaseOrFallback(DashboardBase, DefaultOrleansBase);
            var query = ReloadRevision == 0 ? string.Empty : $"?reload={ReloadRevision}";
            var fragment = string.Equals(Section, "grains", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(GrainFilter)
                ? $"#/grains/{Uri.EscapeDataString(GrainFilter)}"
                : $"#/{Section}";
            return $"{orleansBase}{query}{fragment}";
        }
    }

    public static Rule SupportedSectionRule(string? section) => Decision.Rule(
        "invalid_section",
        section,
        static raw => ResolveCanonicalSection(raw) is null,
        "Operator console section must be runtime, overview, grains, silos, or reminders.");

    public static Rule ValidGrainFilterRule(string? grainFilter) => Decision.Rule(
        "invalid_grain_filter",
        grainFilter,
        static raw => !IsValidGrainFilter(raw),
        "GrainFilter must be 1–128 safe identifier characters without path, query, or script delimiters.");

    public static Rule ValidDashboardBaseRule(string? dashboardBase) => Decision.Rule(
        "invalid_dashboard_base",
        dashboardBase,
        static raw => !TryNormalizeDashboardBase(raw, out _),
        "Operator console base must be '/devui/', '/orleans', or a valid http:// / https:// endpoint.");

    public Rule CanDepartRule(NavigationDeparture departure) => Decision.Rule(
        "navigation_locked",
        (Locked: NavigationLocked, departure.Force),
        static x => x.Locked && !x.Force,
        "Operator inspection view is pinned; unlock navigation or force departure.");

    public Decision<DevUiAppState> SelectSection(
        [Sample("runtime", "overview", "grains", "silos", "reminders", "invalid-tab")] string? section)
    {
        if (Decision.Check("select-section", SupportedSectionRule(section)) is { } refused) { return refused; }
        var canonical = ResolveCanonicalSection(section)!;
        var nextBase = string.Equals(canonical, "runtime", StringComparison.Ordinal)
            ? (DevUiRouteParser.IsOrleansPath(DashboardBase) ? DefaultRuntimeBase : DashboardBase)
            : (DevUiRouteParser.IsRuntimePath(DashboardBase) ? DefaultOrleansBase : DashboardBase);
        var nextFilter = string.Equals(canonical, "grains", StringComparison.Ordinal) ? GrainFilter : null;
        return Decision.Accept(this with
        {
            DashboardBase = nextBase,
            Section = canonical,
            GrainFilter = nextFilter,
            Status = $"DevUI Operator Console · {FormatSectionLabel(canonical)}",
        });
    }

    public Decision<DevUiAppState> FilterByGrain([Sample("AgentNeuron", "bad/grain?filter")] string? grainFilter)
    {
        if (Decision.Check("filter-grain", ValidGrainFilterRule(grainFilter)) is { } refused) { return refused; }
        var clean = grainFilter!.Trim();
        var nextBase = DevUiRouteParser.IsRuntimePath(DashboardBase) ? DefaultOrleansBase : DashboardBase;
        return Decision.Accept(this with
        {
            DashboardBase = nextBase,
            Section = "grains",
            GrainFilter = clean,
            Status = $"DevUI Operator Console · Grains ({clean})",
        });
    }

    public DevUiAppState ClearGrainFilter() => this with
    {
        GrainFilter = null,
        Status = $"DevUI Operator Console · {FormatSectionLabel(Section)}",
    };

    public DevUiAppState Reload() => this with
    {
        ReloadRevision = ReloadRevision == 0 ? 1 : 0,
        Status = $"Reloaded DevUI Operator Console · {FormatSectionLabel(Section)}",
    };

    [IgnoreExplore]
    public DevUiAppState SetNavigationLock(bool locked) => this with { NavigationLocked = locked };

    [IgnoreExplore]
    public Decision<DevUiAppState> ApplyNavigation(BrowserNavArgs? args, string transition = ViewTransition.FadeThrough)
    {
        var normalizedTransition = ViewTransition.Normalize(transition);
        if (args is null) { return Decision.Accept(this with { LastTransition = normalizedTransition }); }
        var (rules, routeSection, effectiveFilter) = ValidateNavigationArgs(args);
        if (rules.Count > 0 && Decision.Check("navigate-to", [.. rules]) is { } refused) { return refused; }
        return Decision.Accept(BuildNavigatedState(args, routeSection, effectiveFilter, normalizedTransition));
    }

    public static string? ResolveCanonicalSection(string? raw) => DevUiRouteParser.ResolveCanonicalSection(raw);
    public static string FormatSectionLabel(string section) => DevUiRouteParser.FormatSectionLabel(section);
    public static bool IsValidDashboardBase(string? candidate) => DevUiRouteParser.TryNormalizeDashboardBase(candidate, out _);
    public static bool TryNormalizeDashboardBase(string? candidate, out string? normalized) => DevUiRouteParser.TryNormalizeDashboardBase(candidate, out normalized);
    public static bool IsValidGrainFilter(string? grainFilter) => DevUiRouteParser.IsValidGrainFilter(grainFilter);
    public override string ToString() => GrainFilter is { Length: > 0 } gf ? $"{Section}:{gf}" : Section;

    private (List<Rule> Rules, string? RouteSection, string? EffectiveFilter) ValidateNavigationArgs(BrowserNavArgs args)
    {
        var rules = new List<Rule>();
        if (!string.IsNullOrWhiteSpace(args.BaseUrl)) { rules.Add(ValidDashboardBaseRule(args.BaseUrl)); }
        string? routeSection = null;
        string? effectiveFilter = null;
        if (!string.IsNullOrWhiteSpace(args.Section))
        {
            routeSection = args.Section;
            rules.Add(SupportedSectionRule(routeSection));
            if (!string.IsNullOrWhiteSpace(args.GrainFilter)) { effectiveFilter = args.GrainFilter; rules.Add(ValidGrainFilterRule(effectiveFilter)); }
        }
        else if (!string.IsNullOrWhiteSpace(args.GrainFilter))
        {
            routeSection = "grains";
            effectiveFilter = args.GrainFilter;
            rules.Add(ValidGrainFilterRule(effectiveFilter));
        }
        else if (!string.IsNullOrWhiteSpace(args.Route))
        {
            DevUiRouteParser.ClassifyRouteOrInput(args.Route, out routeSection, out effectiveFilter, rules, ValidGrainFilterRule);
        }

        return (rules, routeSection, effectiveFilter);
    }

    private DevUiAppState BuildNavigatedState(BrowserNavArgs args, string? routeSection, string? effectiveFilter, string normalizedTransition)
    {
        var nextSection = !string.IsNullOrWhiteSpace(effectiveFilter) && string.IsNullOrWhiteSpace(args.Section)
            ? "grains"
            : (!string.IsNullOrWhiteSpace(routeSection) ? ResolveCanonicalSection(routeSection)! : Section);
        var nextBase = ResolveNextBase(args.BaseUrl, nextSection);
        var nextFilter = string.Equals(nextSection, "grains", StringComparison.Ordinal)
            ? (!string.IsNullOrWhiteSpace(effectiveFilter) ? effectiveFilter.Trim() : (string.IsNullOrWhiteSpace(routeSection) ? GrainFilter : null))
            : null;
        var detail = nextFilter is not null ? $"Grains ({nextFilter})" : FormatSectionLabel(nextSection);
        return this with { DashboardBase = nextBase, Section = nextSection, GrainFilter = nextFilter, LastTransition = normalizedTransition, Status = $"DevUI Operator Console · {detail}" };
    }

    private string ResolveNextBase(string? baseUrl, string nextSection)
    {
        if (!string.IsNullOrWhiteSpace(baseUrl) && TryNormalizeDashboardBase(baseUrl, out var parsedBase)) { return parsedBase!; }
        if (string.Equals(nextSection, "runtime", StringComparison.Ordinal) && DevUiRouteParser.IsOrleansPath(DashboardBase)) { return DefaultRuntimeBase; }
        if (!string.Equals(nextSection, "runtime", StringComparison.Ordinal) && DevUiRouteParser.IsRuntimePath(DashboardBase)) { return DefaultOrleansBase; }
        return DashboardBase;
    }
}
