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
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.DevUI;

[Neuron("app.devui")]
[Screen("app.devui", Title = "DevUI", Icon = "terminal", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed class DevUiApp : EmbeddedWebApp<DevUiAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "devui";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private IHostEnvironment? Environment { get; }

    [ActivatorUtilitiesConstructor]
    public DevUiApp(
        ILogger<DevUiApp> logger,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
    {
        Log = logger;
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

        var breadcrumbs = Breadcrumb(
            GhostButton("DevUI", "terminal")
                .Key("devui:crumb-root")
                .Small()
                .Sends(NavigateToCommand(new BrowserNavArgs(Section: "runtime"), fromNeuron: "app.devui", transition: ViewTransition.FadeThrough))
                .ToNode(),
            GhostButton(DevUiAppState.FormatSectionLabel(state.Section))
                .Key("devui:crumb-section")
                .Small()
                .Sends(new DevUiSelectSection(state.Section))
                .ToNode(),
            state.GrainFilter is { Length: > 0 } gf
                ? new TagPill($"Grain: {gf}", "accent", "cpu")
                : null);

        var sectionNav = OverflowSafeActionRow(
            [
                BuildSectionPill("runtime", "Runtime", state.Section),
                BuildSectionPill("overview", "Orleans", state.Section),
                BuildSectionPill("grains", "Grains", state.Section),
                BuildSectionPill("silos", "Silos", state.Section),
                BuildSectionPill("reminders", "Reminders", state.Section),
            ],
            maxVisible: 5,
            automationName: "DevUI sections");

        var topToolbar = AdaptiveToolbar(
            "DevUI Operator Console",
            subtitle: state.Status,
            actions:
            [
                LastRejection is { } rejection
                    ? StatusPill(StatusKind.Error, string.Join(", ", rejection.Rules))
                    : StatusPill(
                        isSurfaceAvailable ? StatusKind.Done : StatusKind.NeedsYou,
                        !isSurfaceAvailable
                            ? (isRuntimeSection ? "/devui/ · Disabled" : "/orleans · Disabled")
                            : (isRuntimeSection ? "/devui/ · Co-Hosted" : "/orleans · Co-Hosted")),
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
                Button("Reload", Icons.RefreshCw)
                    .Key("devui:reload")
                    .Small()
                    .Sends(new DevUiReload())
                    .ToNode(),
            ],
            maxVisibleActions: 4,
            automationName: "DevUI actions");

        var navRow = HStack(
            Space.Xs,
            breadcrumbs,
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
            sectionNav);

        var toolbar = VStack(Space.Xs, topToolbar, navRow);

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
            $"This host disabled {surfaceName} via configuration or topology policy.")
            .Style(OsMixStyles.Card())[
            VStack(
                Space.Md,
                ErrorBoundaryCard(
                    $"{surfaceName} unavailable",
                    $"The embedded dashboard route is disabled by host configuration or topology policy.",
                    detail: $"Route: {(isRuntimeSection ? DevUiAppState.DefaultRuntimeBase : DevUiAppState.DefaultOrleansBase)}\nEnable setting: {configHint}",
                    retryLabel: altLabel,
                    retryCommand: Sends(new DevUiSelectSection(altSection))),
                Grid(2, Space.Sm)[
                    MetricTile("devui-route", "devui", "Target Route", isRuntimeSection ? DevUiAppState.DefaultRuntimeBase : DevUiAppState.DefaultOrleansBase, statusLabel: "Disabled", statusTone: "working"),
                    MetricTile("devui-policy", "devui", "Config Flag", configHint, statusLabel: "Policy", statusTone: "neutral")
                ],
                RecordCard(
                    "Operator Surface Status",
                    surfaceName,
                    [
                        new("Route", isRuntimeSection ? DevUiAppState.DefaultRuntimeBase : DevUiAppState.DefaultOrleansBase),
                        new("Enable Setting", configHint),
                    ]),
                OverflowSafeActionRow(
                    [
                        PrimaryButton(altLabel, "arrow-right")
                            .Key("devui:switch-enabled-section")
                            .Small()
                            .Sends(new DevUiSelectSection(altSection))
                            .ToNode(),
                        GhostButton("Open Aspire Observatory", "activity")
                            .Key("devui:disabled-open-aspire")
                            .Small()
                            .WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("aspire").Arg!)
                            .ToNode(),
                    ],
                    maxVisible: 2,
                    automationName: "DevUI recovery actions"))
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
