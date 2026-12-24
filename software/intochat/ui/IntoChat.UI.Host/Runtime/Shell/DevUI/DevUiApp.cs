using IntoChat.Host.Configuration;
using IntoChat.UI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.Runtime;
using static IntoChat.UI.Kit;

namespace IntoChat.Apps.DevUI;

internal interface IDevUiAppGrain : IScreen, IGrainWithStringKey;

[GrainType("app.devui")]
[Screen("app.devui", Title = "DevUI", Icon = "terminal", Category = "Developer", Launch = AppLaunch.Maximized)]
public sealed class DevUiApp : EmbeddedWebConsoleBase<DevUiAppState>, IDevUiAppGrain
{
    public const string AppName = "devui";

    private ILogger Log { get; }
    private IConfiguration? Configuration { get; }
    private IHostEnvironment? Environment { get; }

    [ActivatorUtilitiesConstructor]
    public DevUiApp(
        [PersistentState("app-devui", "brain-state")] IPersistentState<DevUiAppState> state,
        ILogger<DevUiApp> logger,
        IConfiguration? configuration = null,
        IHostEnvironment? environment = null)
        : base(state)
    {
        Log = logger;
        Configuration = configuration;
        Environment = environment;
    }

    public DevUiApp(ILogger<DevUiApp> logger, IConfiguration? configuration = null, IHostEnvironment? environment = null)
        : this(new InMemoryPersistentState<DevUiAppState>(), logger, configuration, environment)
    {
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<DevUiApp>(
        AppName,
        "1.0.0",
        description: "Unified co-hosted developer console (/devui/) and Microsoft Orleans grain dashboard (/orleans).",
        operations:
        [
            new("open", "Open the co-hosted DevUI Runtime Console or /orleans Grain Dashboard."),
            new("select-section", "Switch between runtime, overview, grains, silos, and reminders."),
            new("filter-grain", "Focus the Orleans Grains view on a specific grain type or activation filter."),
            new("reload", "Reload the active DevUI or Orleans Dashboard frame."),
        ]);

    public new DevUiAppState State => base.State;

    public View Render() => PreviewView(State);

    private new async Task<bool> ApplyDecisionAsync(Decision<DevUiAppState> decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.IsRefused)
        {
            await PublishEphemeral(decision.Rejection).ConfigureAwait(true);
            await Show(State with { LastRejection = decision.Rejection }).ConfigureAwait(true);
            return false;
        }

        var next = decision.Next with { LastRejection = null };
        await (decision.Events.Count > 0 ? Save(next, decision.Events) : Show(next)).ConfigureAwait(true);
        return true;
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        Log.LogDebug("Activated DevUiApp operator console.");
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

        return ApplyDecisionAsync(State.ApplyOpen(section, request.GrainFilter, route, request.BaseUrl));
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
        return Show(State.ClearGrainFilter());
    }

    [On]
    public Task Reload(DevUiReload request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Show(State.Reload());
    }

    protected override Node RenderNode(DevUiAppState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var isRuntime = string.Equals(state.Section, "runtime", StringComparison.Ordinal);
        var available = IsSurfaceAvailable(state, isRuntime);
        var toolbar = VStack(Space.Xs, BuildTopToolbar(state, isRuntime, available), BuildNavRow(state));
        if (!available)
        {
            return BuildCenteredCardShell("devui-shell", "IntoChat DevUI", toolbar, RenderDisabledSurface(isRuntime));
        }

        return RenderEmbeddedSurface("devui-shell", "devui-browser", "IntoChat DevUI", state.CurrentUrl, toolbar, string.Empty);
    }

    private Node BuildTopToolbar(DevUiAppState state, bool isRuntime, bool available) => HStack(
        Space.Sm,
        new Heading("DevUI Operator Console", 2, state.Status),
        new Spacer(0),
        new ActionRowNode(
        [
            State.LastRejection is { } rejection
                ? StatusPill(StatusKind.Error, string.Join(", ", rejection.Rules))
                : StatusPill(available ? StatusKind.Done : StatusKind.NeedsYou, !available ? (isRuntime ? "/devui/ · Disabled" : "/orleans · Disabled") : (isRuntime ? "/devui/ · Co-Hosted" : "/orleans · Co-Hosted")),
            new Button("devui:open-creator", "Creator ↗", Intent: AppSignals.OpenApp("creator")) { Small = true, Icon = "cpu" },
            new Button("devui:open-aspire", "Aspire ↗", Intent: AppSignals.OpenApp("aspire")) { Small = true, Icon = "activity" },
            Kit.Button("Reload", new DevUiReload(), icon: Icons.RefreshCw, key: "devui:reload", small: true),
        ], MaxVisible: 4, AutomationName: "DevUI actions"));

    private static Node BuildNavRow(DevUiAppState state) => HStack(
        Space.Xs,
        HStack(
            Space.Xs,
            Kit.Button("DevUI", new DevUiSelectSection("runtime"), ButtonVariant.Ghost, "terminal", "devui:crumb-root", small: true),
            Kit.Button(DevUiAppState.FormatSectionLabel(state.Section), new DevUiSelectSection(state.Section), ButtonVariant.Ghost, key: "devui:crumb-section", small: true),
            state.GrainFilter is { Length: > 0 } gf ? new TagPill($"Grain: {gf}", "accent", "cpu") : null),
        state.GrainFilter is { Length: > 0 } filter ? StatusPill(StatusKind.Working, $"Grain: {filter}") : null,
        state.GrainFilter is { Length: > 0 } ? Kit.Button("Clear", new DevUiClearFilter(), ButtonVariant.Ghost, key: "devui:clear-filter", small: true) : null,
        new Spacer(0),
        new ActionRowNode(
        [
            BuildSectionPill("runtime", "Runtime", state.Section),
            BuildSectionPill("overview", "Orleans", state.Section),
            BuildSectionPill("grains", "Grains", state.Section),
            BuildSectionPill("silos", "Silos", state.Section),
            BuildSectionPill("reminders", "Reminders", state.Section),
        ], MaxVisible: 5, AutomationName: "DevUI sections"));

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
        return new Card($"{name} is disabled", $"This host disabled {name} via configuration or topology policy.",
        [
            VStack(
                Space.Md,
                new ErrorBoundaryNode($"{name} unavailable", "The embedded dashboard route is disabled by host configuration or topology policy.", $"Route: {route}\nEnable setting: {flag}", Kit.Button(altLabel, new DevUiSelectSection(altSection))),
                Grid(2, Space.Sm,
                    new MetricTileNode("devui-route", "devui", "Target Route", route, StatusLabel: "Disabled", StatusTone: "working"),
                    new MetricTileNode("devui-policy", "devui", "Config Flag", flag, StatusLabel: "Policy", StatusTone: "neutral")),
                new DataTable("Operator Surface Status", ["Property", "Value"], [["Route", route], ["Enable Setting", flag]]),
                new ActionRowNode(
                [
                    Kit.Button(altLabel, new DevUiSelectSection(altSection), ButtonVariant.Primary, "arrow-right", "devui:switch-enabled-section", small: true),
                    Kit.Button("Open Aspire Observatory", new Intent(IntentKind.OpenWindow, AppSignals.OpenApp("aspire").Arg), ButtonVariant.Ghost, "activity", "devui:disabled-open-aspire", small: true),
                ], MaxVisible: 2, AutomationName: "DevUI recovery actions"))
        ]);
    }

    private static Node BuildSectionPill(string sectionId, string label, string activeSection)
        => Kit.Button(
            label,
            new DevUiSelectSection(sectionId),
            string.Equals(sectionId, activeSection, StringComparison.Ordinal) ? ButtonVariant.Primary : ButtonVariant.Ghost,
            key: $"devui:section:{sectionId}",
            small: true);
}
