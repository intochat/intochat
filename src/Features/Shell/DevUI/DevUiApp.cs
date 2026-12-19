using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.DevUI;

[Neuron("app.devui")]
[Screen("app.devui", Title = "DevUI", Icon = "terminal", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed class DevUiApp : EmbeddedWebConsoleBase<DevUiAppState>, INavigatedTo<BrowserNavArgs>, INavigatedFrom
{
    public const string AppName = "devui";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private IHostEnvironment? Environment { get; }

    [ActivatorUtilitiesConstructor]
    public DevUiApp(ILogger<DevUiApp> logger, IConfiguration? configuration = null, IHostEnvironment? environment = null)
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
        return departure.Force && State.NavigationLocked ? Store(State with { NavigationLocked = false }) : Task.CompletedTask;
    }

    [On]
    public Task Open(DevUiOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var section = !string.IsNullOrWhiteSpace(request.Section) ? request.Section : request.View;
        var route = !string.IsNullOrWhiteSpace(request.Input) ? request.Input : request.Path;
        if (string.IsNullOrWhiteSpace(section) && string.IsNullOrWhiteSpace(request.GrainFilter) && string.IsNullOrWhiteSpace(request.BaseUrl) && string.IsNullOrWhiteSpace(route))
        {
            return Show(State);
        }

        return ApplyDecisionAsync(State.ApplyNavigation(new BrowserNavArgs(Section: section, GrainFilter: request.GrainFilter, Route: route, BaseUrl: request.BaseUrl), ViewTransition.FadeThrough));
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
        var isRuntime = string.Equals(state.Section, "runtime", StringComparison.Ordinal);
        var available = IsSurfaceAvailable(state, isRuntime);
        var toolbar = VStack(Space.Xs, BuildTopToolbar(state, isRuntime, available), BuildNavRow(state));
        if (!available)
        {
            return BuildCenteredCardShell("devui-shell", "IntoChat.OS DevUI", toolbar, RenderDisabledSurface(isRuntime), transition: ActiveTransition);
        }

        return RenderEmbeddedSurface("devui-shell", "devui-browser", "IntoChat.OS DevUI", state.CurrentUrl, toolbar, ActiveTransition);
    }

    private Node BuildTopToolbar(DevUiAppState state, bool isRuntime, bool available) => AdaptiveToolbar(
        "DevUI Operator Console",
        subtitle: state.Status,
        actions:
        [
            LastRejection is { } rejection
                ? StatusPill(StatusKind.Error, string.Join(", ", rejection.Rules))
                : StatusPill(available ? StatusKind.Done : StatusKind.NeedsYou, !available ? (isRuntime ? "/devui/ · Disabled" : "/orleans · Disabled") : (isRuntime ? "/devui/ · Co-Hosted" : "/orleans · Co-Hosted")),
            new Button("devui:open-creator", "Creator ↗", Intent: AppSignals.OpenApp("creator")) { Small = true, Icon = "cpu" },
            new Button("devui:open-aspire", "Aspire ↗", Intent: AppSignals.OpenApp("aspire")) { Small = true, Icon = "activity" },
            Button("Reload", Icons.RefreshCw).Key("devui:reload").Small().Sends(new DevUiReload()).ToNode(),
        ],
        maxVisibleActions: 4,
        automationName: "DevUI actions");

    private static Node BuildNavRow(DevUiAppState state) => HStack(
        Space.Xs,
        Breadcrumb(
            GhostButton("DevUI", "terminal").Key("devui:crumb-root").Small().Sends(NavigateToCommand(new BrowserNavArgs(Section: "runtime"), fromNeuron: "app.devui", transition: ViewTransition.FadeThrough)).ToNode(),
            GhostButton(DevUiAppState.FormatSectionLabel(state.Section)).Key("devui:crumb-section").Small().Sends(new DevUiSelectSection(state.Section)).ToNode(),
            state.GrainFilter is { Length: > 0 } gf ? new TagPill($"Grain: {gf}", "accent", "cpu") : null),
        state.GrainFilter is { Length: > 0 } filter ? StatusPill(StatusKind.Working, $"Grain: {filter}") : null,
        state.GrainFilter is { Length: > 0 } ? GhostButton("Clear").Key("devui:clear-filter").Small().Sends(new DevUiClearFilter()).ToNode() : null,
        FlexSpacer(),
        OverflowSafeActionRow(
        [
            BuildSectionPill("runtime", "Runtime", state.Section),
            BuildSectionPill("overview", "Orleans", state.Section),
            BuildSectionPill("grains", "Grains", state.Section),
            BuildSectionPill("silos", "Silos", state.Section),
            BuildSectionPill("reminders", "Reminders", state.Section),
        ], maxVisible: 5, automationName: "DevUI sections"));

    private bool IsSurfaceAvailable(DevUiAppState state, bool isRuntime)
    {
        if (Uri.TryCreate(state.DashboardBase, UriKind.Absolute, out _) || (Configuration is null && Environment is null)) { return true; }
        var topology = IntoChatOSNames.CanonicalTopology(Configuration?[IntoChatOSNames.TopologyKey]);
        var isLocal = string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase);
        var isCloud = string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase);
        if (isRuntime)
        {
            var enabled = bool.TryParse(Configuration?["IntoChatOS:DevUI:Enabled"], out var b) ? b : (bool?)null;
            return enabled != false && (!isCloud || enabled == true) && (Environment is null || Environment.IsDevelopment() || isLocal);
        }

        var orleans = bool.TryParse(Configuration?["OrleansDashboard:Enabled"] ?? Configuration?["IntoChatOS:OrleansDashboard:Enabled"], out var ob) ? ob : (bool?)null;
        return orleans != false && (!isCloud || orleans == true);
    }

    private static Node RenderDisabledSurface(bool isRuntime)
    {
        var name = isRuntime ? "DevUI Runtime Console (/devui/)" : "Orleans Grain Dashboard (/orleans)";
        var flag = isRuntime ? "IntoChatOS:DevUI:Enabled=true" : "OrleansDashboard:Enabled=true";
        var altSection = isRuntime ? "overview" : "runtime";
        var altLabel = isRuntime ? "Switch to Orleans Overview" : "Switch to DevUI Runtime";
        var route = isRuntime ? DevUiAppState.DefaultRuntimeBase : DevUiAppState.DefaultOrleansBase;
        return Card($"{name} is disabled", $"This host disabled {name} via configuration or topology policy.").Style(OsMixStyles.Card())[
            VStack(
                Space.Md,
                ErrorBoundaryCard($"{name} unavailable", "The embedded dashboard route is disabled by host configuration or topology policy.", $"Route: {route}\nEnable setting: {flag}", altLabel, Sends(new DevUiSelectSection(altSection))),
                Grid(2, Space.Sm)[
                    MetricTile("devui-route", "devui", "Target Route", route, statusLabel: "Disabled", statusTone: "working"),
                    MetricTile("devui-policy", "devui", "Config Flag", flag, statusLabel: "Policy", statusTone: "neutral")
                ],
                RecordCard("Operator Surface Status", name, [new("Route", route), new("Enable Setting", flag)]),
                OverflowSafeActionRow(
                [
                    PrimaryButton(altLabel, "arrow-right").Key("devui:switch-enabled-section").Small().Sends(new DevUiSelectSection(altSection)).ToNode(),
                    GhostButton("Open Aspire Observatory", "activity").Key("devui:disabled-open-aspire").Small().WithIntent(IntentKind.OpenWindow, AppSignals.OpenApp("aspire").Arg!).ToNode(),
                ], maxVisible: 2, automationName: "DevUI recovery actions"))];
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
        => (string.Equals(sectionId, activeSection, StringComparison.Ordinal) ? PrimaryButton(label) : GhostButton(label))
            .Key($"devui:section:{sectionId}")
            .Small()
            .Sends(new DevUiSelectSection(sectionId));
}
