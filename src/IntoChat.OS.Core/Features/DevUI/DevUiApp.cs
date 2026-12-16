/*
# DevUI Operator Console
Role: Operator
Shipped: true
Operations: open, select-section, filter-grain, reload, ui.navigate-to, ui.navigate-from

Unified full-bleed WebBrowser Operator Console (`app.devui`) combining IntoChat OS's co-hosted `/devui/`
Runtime Console and `/orleans` Grain Dashboard (`Overview`, `Grains`, `Silos`, `Reminders`, and grain-type deep-links),
with direct launch into Creator and Aspire.
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using static IntoChat.OS.UI.Kit;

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
    public const string DefaultRuntimeBase = "/devui/";
    public const string DefaultOrleansBase = "/orleans";

    public static readonly string[] SupportedSections =
    [
        "runtime",
        "overview",
        "grains",
        "silos",
        "reminders",
    ];

    public DevUiAppState()
        : this(
            DashboardBase: DefaultRuntimeBase,
            Section: "runtime",
            GrainFilter: null,
            NavigationLocked: false,
            ReloadRevision: 0,
            LastTransition: ViewTransition.None,
            Status: "DevUI Operator Console · Runtime")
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
                var baseUrl = IsOrleansPath(DashboardBase) ? DefaultRuntimeBase : NormalizeDashboardBaseOrFallback(DashboardBase, DefaultRuntimeBase);
                return ReloadRevision == 0 ? baseUrl : $"{baseUrl}?r={ReloadRevision}";
            }

            var orleansBase = IsRuntimePath(DashboardBase) ? DefaultOrleansBase : NormalizeDashboardBaseOrFallback(DashboardBase, DefaultOrleansBase);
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
        if (Decision.Check("select-section", SupportedSectionRule(section)) is { } refused)
        {
            return refused;
        }

        var canonical = ResolveCanonicalSection(section)!;
        var nextBase = string.Equals(canonical, "runtime", StringComparison.Ordinal)
            ? (IsOrleansPath(DashboardBase) ? DefaultRuntimeBase : DashboardBase)
            : (IsRuntimePath(DashboardBase) ? DefaultOrleansBase : DashboardBase);
        var nextFilter = string.Equals(canonical, "grains", StringComparison.Ordinal) ? GrainFilter : null;
        return Decision.Accept(this with
        {
            DashboardBase = nextBase,
            Section = canonical,
            GrainFilter = nextFilter,
            Status = $"DevUI Operator Console · {FormatSectionLabel(canonical)}",
        });
    }

    public Decision<DevUiAppState> FilterByGrain(
        [Sample("AgentNeuron", "bad/grain?filter")] string? grainFilter)
    {
        if (Decision.Check("filter-grain", ValidGrainFilterRule(grainFilter)) is { } refused)
        {
            return refused;
        }

        var clean = grainFilter!.Trim();
        var nextBase = IsRuntimePath(DashboardBase) ? DefaultOrleansBase : DashboardBase;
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
    public DevUiAppState SetNavigationLock(bool locked) => this with
    {
        NavigationLocked = locked,
    };

    [IgnoreExplore]
    public Decision<DevUiAppState> ApplyNavigation(BrowserNavArgs? args, string transition = ViewTransition.FadeThrough)
    {
        var normalizedTransition = ViewTransition.Normalize(transition);
        if (args is null)
        {
            return Decision.Accept(this with { LastTransition = normalizedTransition });
        }

        var rules = new List<Rule>();
        if (!string.IsNullOrWhiteSpace(args.BaseUrl))
        {
            rules.Add(ValidDashboardBaseRule(args.BaseUrl));
        }

        string? routeSection = null;
        string? effectiveGrainFilter = null;

        if (!string.IsNullOrWhiteSpace(args.Section))
        {
            routeSection = args.Section;
            rules.Add(SupportedSectionRule(routeSection));
            if (!string.IsNullOrWhiteSpace(args.GrainFilter))
            {
                effectiveGrainFilter = args.GrainFilter;
                rules.Add(ValidGrainFilterRule(effectiveGrainFilter));
            }
        }
        else if (!string.IsNullOrWhiteSpace(args.GrainFilter))
        {
            routeSection = "grains";
            effectiveGrainFilter = args.GrainFilter;
            rules.Add(ValidGrainFilterRule(effectiveGrainFilter));
        }
        else if (!string.IsNullOrWhiteSpace(args.Route))
        {
            ClassifyRouteOrInput(args.Route, out routeSection, out effectiveGrainFilter, rules);
        }

        if (rules.Count > 0 && Decision.Check("navigate-to", [.. rules]) is { } refused)
        {
            return refused;
        }

        var nextSection = !string.IsNullOrWhiteSpace(effectiveGrainFilter) && string.IsNullOrWhiteSpace(args.Section)
            ? "grains"
            : (!string.IsNullOrWhiteSpace(routeSection) ? ResolveCanonicalSection(routeSection)! : Section);

        var nextBase = DashboardBase;
        if (!string.IsNullOrWhiteSpace(args.BaseUrl) && TryNormalizeDashboardBase(args.BaseUrl, out var parsedBase))
        {
            nextBase = parsedBase!;
        }
        else if (string.Equals(nextSection, "runtime", StringComparison.Ordinal) && IsOrleansPath(nextBase))
        {
            nextBase = DefaultRuntimeBase;
        }
        else if (!string.Equals(nextSection, "runtime", StringComparison.Ordinal) && IsRuntimePath(nextBase))
        {
            nextBase = DefaultOrleansBase;
        }

        var nextFilter = string.Equals(nextSection, "grains", StringComparison.Ordinal)
            ? (!string.IsNullOrWhiteSpace(effectiveGrainFilter)
                ? effectiveGrainFilter!.Trim()
                : (string.IsNullOrWhiteSpace(routeSection) ? GrainFilter : null))
            : null;

        var detail = nextFilter is not null ? $"Grains ({nextFilter})" : FormatSectionLabel(nextSection);
        return Decision.Accept(this with
        {
            DashboardBase = nextBase,
            Section = nextSection,
            GrainFilter = nextFilter,
            LastTransition = normalizedTransition,
            Status = $"DevUI Operator Console · {detail}",
        });
    }

    public static string? ResolveCanonicalSection(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var slug = raw.Trim().TrimStart('#').Trim('/').ToLowerInvariant();
        return slug switch
        {
            "runtime" or "devui" or "console" => "runtime",
            "overview" or "dashboard" or "orleans" => "overview",
            "grains" or "grain" => "grains",
            "silos" or "silo" => "silos",
            "reminders" or "reminder" => "reminders",
            _ => null,
        };
    }

    public static string FormatSectionLabel(string section) => section switch
    {
        "runtime" => "Runtime",
        "overview" => "Orleans Overview",
        "grains" => "Orleans Grains",
        "silos" => "Orleans Silos",
        "reminders" => "Orleans Reminders",
        _ => "Runtime",
    };

    public static bool IsValidDashboardBase(string? candidate)
        => TryNormalizeDashboardBase(candidate, out _);

    public static bool TryNormalizeDashboardBase(string? candidate, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        var trimmed = candidate.Trim();
        if (IsRuntimePath(trimmed))
        {
            normalized = DefaultRuntimeBase;
            return true;
        }

        if (IsOrleansPath(trimmed))
        {
            normalized = DefaultOrleansBase;
            return true;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if ((uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        normalized = string.IsNullOrEmpty(path)
            ? $"{uri.GetLeftPart(UriPartial.Authority)}{DefaultOrleansBase}"
            : $"{uri.GetLeftPart(UriPartial.Authority)}{path}";
        return true;
    }

    public static bool IsValidGrainFilter(string? grainFilter)
    {
        if (string.IsNullOrWhiteSpace(grainFilter))
        {
            return false;
        }

        var trimmed = grainFilter.Trim();
        if (trimmed.Length is < 1 or > 128)
        {
            return false;
        }

        var hasLetterOrDigit = false;
        foreach (var ch in trimmed)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                hasLetterOrDigit = true;
                continue;
            }

            if (ch is not ('_' or '-' or '.' or ':' or '+' or '`'))
            {
                return false;
            }
        }

        return hasLetterOrDigit;
    }

    private static bool IsRuntimePath(string? raw)
        => string.Equals(raw?.Trim(), "/devui", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw?.Trim(), DefaultRuntimeBase, StringComparison.OrdinalIgnoreCase);

    private static bool IsOrleansPath(string? raw)
        => string.Equals(raw?.Trim(), DefaultOrleansBase, StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw?.Trim(), "/orleans/", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeDashboardBaseOrFallback(string? raw, string fallback)
        => TryNormalizeDashboardBase(raw, out var normalized) ? normalized! : fallback;

    private static void ClassifyRouteOrInput(
        string rawRoute,
        out string? routeSection,
        out string? effectiveGrainFilter,
        List<Rule> rules)
    {
        routeSection = null;
        effectiveGrainFilter = null;

        var clean = rawRoute.Trim();
        if (clean.Length == 0)
        {
            return;
        }

        if (IsRuntimePath(clean))
        {
            routeSection = "runtime";
            return;
        }

        var hashIdx = clean.IndexOf('#', StringComparison.Ordinal);
        if (hashIdx >= 0)
        {
            clean = clean[(hashIdx + 1)..];
        }
        else if (clean.StartsWith("/orleans/", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean["/orleans/".Length..];
        }
        else if (string.Equals(clean, "/orleans", StringComparison.OrdinalIgnoreCase))
        {
            routeSection = "overview";
            return;
        }

        clean = clean.Trim('/');
        if (clean.Length == 0)
        {
            return;
        }

        if (ResolveCanonicalSection(clean) is { } canonical)
        {
            routeSection = canonical;
            return;
        }

        const string grainsPrefix = "grains/";
        if (clean.StartsWith(grainsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            routeSection = "grains";
            effectiveGrainFilter = clean[grainsPrefix.Length..].Trim('/');
            rules.Add(ValidGrainFilterRule(effectiveGrainFilter));
            return;
        }

        routeSection = "grains";
        effectiveGrainFilter = clean;
        rules.Add(ValidGrainFilterRule(effectiveGrainFilter));
    }

    public override string ToString()
        => GrainFilter is { Length: > 0 } gf ? $"{Section}:{gf}" : Section;
}

[Neuron("app.devui")]
[Screen("app.devui", Title = "DevUI", Icon = "terminal", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed class DevUiApp : EmbeddedWebApp<DevUiAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "devui";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private IHostEnvironment? Environment { get; }

    public DevUiApp() : this(null, null, null) { }

    [ActivatorUtilitiesConstructor]
    public DevUiApp(
        ILogger<DevUiApp>? logger = null,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
    {
        Log = (ILogger?)logger ?? NullLogger<DevUiApp>.Instance;
        Configuration = configuration;
        Environment = environment;
    }

    public static AppBundle Bundle => AppBundle.FromScreen<DevUiApp>(
        AppName,
        "1.0.0",
        description: "Unified co-hosted developer console (/devui/) and Microsoft Orleans grain dashboard (/orleans).",
        operations:
        [
            new("open", "Open the co-hosted DevUI Runtime Console or /orleans Grain Dashboard."),
            new("select-section", "Switch between runtime, overview, grains, silos, and reminders."),
            new("filter-grain", "Focus the Orleans Grains view on a specific grain type or activation filter."),
            new("reload", "Reload the active DevUI or Orleans Dashboard frame."),
            new(UiNavigateTo.SignalAlias, "Navigate into DevUI with typed BrowserNavArgs."),
            new(UiNavigateFrom.SignalAlias, "Evaluate departure rules before leaving DevUI."),
        ]);

    public new DevUiAppState State => base.State;

    public View Render() => PreviewView(State);

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        Log.LogDebug("Activated DevUiApp operator console.");
    }

    public Task OnNavigatedTo(NavigationArrival<BrowserNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        return ApplyDecisionAsync(State.ApplyNavigation(arrival.Args, arrival.Transition));
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return State.CanDepartRule(departure);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return departure.Force && State.NavigationLocked
            ? Store(State with { NavigationLocked = false })
            : Task.CompletedTask;
    }

    [On]
    public Task Open(DevUiOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var requestedSection = !string.IsNullOrWhiteSpace(request.Section) ? request.Section : request.View;
        var route = !string.IsNullOrWhiteSpace(request.Input) ? request.Input : request.Path;
        if (string.IsNullOrWhiteSpace(requestedSection)
            && string.IsNullOrWhiteSpace(request.GrainFilter)
            && string.IsNullOrWhiteSpace(request.BaseUrl)
            && string.IsNullOrWhiteSpace(route))
        {
            return Show(State);
        }

        var nav = new BrowserNavArgs(
            Section: requestedSection,
            GrainFilter: request.GrainFilter,
            Route: route,
            BaseUrl: request.BaseUrl);
        return ApplyDecisionAsync(State.ApplyNavigation(nav, ViewTransition.FadeThrough));
    }

    [On]
    public Task SelectSection(DevUiSelectSection request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.SelectSection(request.Section));
    }

    [On]
    public Task FilterGrain(DevUiFilterGrain request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyDecisionAsync(State.FilterByGrain(request.GrainFilter));
    }

    [On]
    public Task ClearFilter(DevUiClearFilter request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Store(State.ClearGrainFilter());
    }

    [On]
    public Task Reload(DevUiReload request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Store(State.Reload());
    }

    protected override Node Render(DevUiAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var isRuntimeSection = string.Equals(state.Section, "runtime", StringComparison.Ordinal);
        var isSurfaceAvailable = IsSurfaceAvailable(state, isRuntimeSection);

        var toolbar = HStack(
            Space.Xs,
            BuildSectionPill("runtime", "Runtime", state.Section),
            BuildSectionPill("overview", "Orleans", state.Section),
            BuildSectionPill("grains", "Grains", state.Section),
            BuildSectionPill("silos", "Silos", state.Section),
            BuildSectionPill("reminders", "Reminders", state.Section),
            state.GrainFilter is { Length: > 0 } filter
                ? StatusPill(StatusKind.Working, $"Grain: {filter}")
                : null,
            state.GrainFilter is { Length: > 0 }
                ? GhostButton("Clear")
                    .Key("devui:clear-filter")
                    .Small()
                    .Sends(new DevUiClearFilter())
                    .ToNode()
                : null,
            FlexSpacer(),
            LastRejection is { } rejection
                ? StatusPill(StatusKind.Error, string.Join(", ", rejection.Rules))
                : null,
            new Button("devui:open-creator", "Creator ↗", Intent: AppSignals.OpenApp(Creator.CreatorApp.AppName))
            {
                Small = true,
                Icon = "cpu",
            },
            new Button("devui:open-aspire", "Aspire ↗", Intent: AppSignals.OpenApp("aspire"))
            {
                Small = true,
                Icon = "activity",
            },
            StatusPill(
                isSurfaceAvailable ? StatusKind.Done : StatusKind.NeedsYou,
                !isSurfaceAvailable
                    ? (isRuntimeSection ? "/devui/ · Disabled" : "/orleans · Disabled")
                    : (isRuntimeSection ? "/devui/ · Co-Hosted" : "/orleans · Co-Hosted")),
            Button("Reload", Icons.RefreshCw)
                .Key("devui:reload")
                .Small()
                .Sends(new DevUiReload()));

        if (!isSurfaceAvailable)
        {
            return AppShell(
                "devui-shell",
                sidebar: null,
                body: RenderDisabledSurface(isRuntimeSection),
                toolbar: toolbar,
                inspector: null,
                automationName: "IntoChat.OS DevUI",
                transition: ActiveTransition);
        }

        return RenderEmbeddedSurface(
            shellKey: "devui-shell",
            browserKey: "devui-browser",
            title: "IntoChat.OS DevUI",
            url: state.CurrentUrl,
            toolbar: toolbar,
            transition: ActiveTransition);
    }

    private bool IsSurfaceAvailable(DevUiAppState state, bool isRuntimeSection)
    {
        if (Uri.TryCreate(state.DashboardBase, UriKind.Absolute, out _))
        {
            return true;
        }

        if (Configuration is null && Environment is null)
        {
            return true;
        }

        var topology = IntoChatOSNames.CanonicalTopology(Configuration?[IntoChatOSNames.TopologyKey]);
        var isLocal = string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase);
        var isCloud = string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase);

        if (isRuntimeSection)
        {
            var explicitDevUi = ParseBool(Configuration?["IntoChatOS:DevUI:Enabled"]);
            if (explicitDevUi == false)
            {
                return false;
            }

            if (isCloud && explicitDevUi != true)
            {
                return false;
            }

            if (Environment is not null && !Environment.IsDevelopment() && !isLocal)
            {
                return false;
            }

            return true;
        }

        var explicitOrleans = ParseBool(Configuration?["OrleansDashboard:Enabled"])
            ?? ParseBool(Configuration?["IntoChatOS:OrleansDashboard:Enabled"]);
        if (explicitOrleans == false)
        {
            return false;
        }

        if (isCloud && explicitOrleans != true)
        {
            return false;
        }

        return true;
    }

    private static bool? ParseBool(string? raw)
        => bool.TryParse(raw, out var value) ? value : null;

    private static Node RenderDisabledSurface(bool isRuntimeSection)
    {
        var surfaceName = isRuntimeSection ? "DevUI Runtime Console (/devui/)" : "Orleans Grain Dashboard (/orleans)";
        var configHint = isRuntimeSection ? "IntoChatOS:DevUI:Enabled=true" : "OrleansDashboard:Enabled=true";
        var altSection = isRuntimeSection ? "overview" : "runtime";
        var altLabel = isRuntimeSection ? "Switch to Orleans Overview" : "Switch to DevUI Runtime";

        var card = Card(
            $"{surfaceName} is disabled",
            $"This host disabled {surfaceName} via configuration or topology policy.")[
            VStack(
                Space.Md,
                RecordCard(
                    "Operator Surface Status",
                    surfaceName,
                    [
                        new("Route", isRuntimeSection ? DevUiAppState.DefaultRuntimeBase : DevUiAppState.DefaultOrleansBase),
                        new("Enable Setting", configHint),
                    ]),
                HStack(
                    Space.Sm,
                    PrimaryButton(altLabel, "arrow-right")
                        .Key("devui:switch-enabled-section")
                        .Small()
                        .Sends(new DevUiSelectSection(altSection)),
                    GhostButton("Open Aspire Observatory", "activity")
                        .Key("devui:disabled-open-aspire")
                        .Small()
                        .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("aspire").Arg!)))
        ];

        return new Column([new Row([FlexSpacer(), card, FlexSpacer()]) { Extents = [0, 620, 0] }])
        {
            Padding = 32,
        };
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
    {
        var selected = string.Equals(sectionId, activeSection, StringComparison.Ordinal);
        var builder = selected ? PrimaryButton(label) : GhostButton(label);
        return builder
            .Key($"devui:section:{sectionId}")
            .Small()
            .Sends(new DevUiSelectSection(sectionId));
    }
}
