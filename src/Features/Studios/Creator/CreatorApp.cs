using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.UI.Controls;
using IntoChat.OS.Sandbox.Wire;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Orleans;

namespace IntoChat.OS.Apps.Creator;

[DigitalBrain.Access.OwnerSurface]
[Neuron("app.creator"), Screen("app.creator", Title = "Creator", Icon = "cpu", Category = "Developer")]
public sealed partial class CreatorApp : AggregateScreen<CreatorWorkspaceState>, INavigatedTo<StudioNavArgs>, INavigatedFrom
{
    private const string ApprovalsKey = "approvals/index";
    private const string ExportSkillPrefix = "export-skill:";

    public const int EdgeSignals = 20;
    public const int MaxHops = 2000;
    public const string AppName = ShippedApps.Creator;

    private readonly ILogger _logger;
    private readonly TimeProvider? _time;
    private readonly IIdentityClient? _identity;
    private readonly IGrainFactory? _grains;
    private readonly IRoslynSandboxBridge? _roslynBridge;
    private readonly BrainResonanceCoordinator? _resonance;
    private readonly TimeSpan[] _scenarioBudget;
    private readonly Func<string, IReadOnlyDictionary<string, string>, string?, CancellationToken, Task<string>>[] _scenarioRunner;
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.Ordinal);
    private CreatorServices? _services;

    [ActivatorUtilitiesConstructor]
    public CreatorApp(
        ILogger<CreatorApp> logger,
        TimeProvider? time = null,
        IIdentityClient? identity = null,
        IGrainFactory? grains = null,
        IRoslynSandboxBridge? roslynBridge = null,
        BrainResonanceCoordinator? resonance = null)
    {
        _logger = logger;
        _time = time;
        _identity = identity;
        _grains = grains;
        _roslynBridge = roslynBridge;
        _resonance = resonance;
        _scenarioBudget = [TimeSpan.FromSeconds(30)];
        _scenarioRunner = [NoScenarioRuns];
    }

    internal CreatorServices Services => _services ??= new(this);

    public TimeSpan ScenarioBudget
    {
        get => _scenarioBudget[0];
        set => _scenarioBudget[0] = value;
    }

    public Func<string, IReadOnlyDictionary<string, string>, string?, CancellationToken, Task<string>> RunScenarios
    {
        get => _scenarioRunner[0];
        set => _scenarioRunner[0] = value ?? NoScenarioRuns;
    }

    private static Task<string> NoScenarioRuns(string alias, IReadOnlyDictionary<string, string> files, string? scenario, CancellationToken ct)
        => Task.FromResult("Scenario runs are not available in this brain.");

    public static AppBundle Bundle => AppBundle.FromScreen<CreatorApp>(
        "creator",
        "4.0.0",
        description: "Plain-English Reqnroll .feature specification workbench, C# Brain.On<T>() behavior compiler & hot-mounter, and 3D brain topology studio.",
        operations:
        [
            new("open", "Show the behavior workbench or open a trace/node."),
            new("select", "Inspect a node, an edge, a pulse, or switch Studio view/tab."),
            new("trace", "Inspect a whole trace by its id."),
            new("replay", "Step the replay timeline: first, prev, toggle, next, last, a step index, or stop."),
            new("scenario", "Run a unit or behavior's scenarios and show the transcript."),
            new("share", "Publish the inspected unit as an interactive App-Post on your profile."),
            new("run", "Inspect an active change run pipeline and unified diff."),
            new("approve", "Approve and promote a pending change run or hot-mount consent."),
            new("reject", "Reject and abort a pending change run."),
            new("revoke-script", "Revoke grants for an external C# script."),
            new("select-behavior", "Select a built-in, mounted, saved, or draft behavior script in the workbench."),
            new("new-behavior", "Create a new plain-English .feature + C# behavior draft."),
            new("edit-behavior-feature", "Update the plain-English Gherkin .feature specification text."),
            new("edit-behavior-script", "Update the C# behavior script source and re-inspect AST capabilities."),
            new("toggle-script-editor", "Show or hide the inline C# behavior script editor."),
            new("run-scenarios", "Deterministically parse, compile, and run the active .feature scenarios."),
            new("hot-mount", "Compile, verify SHA-256, and hot-mount the behavior script to IBehaviorHost."),
            new("unmount-behavior", "Drain and unmount a mounted behavior script from IBehaviorHost."),
            new("open-share-sheet", "Open the Experience packaging and sharing sheet."),
            new("share-sheet-step", "Navigate steps or toggle included behaviors in ShareSheet."),
            new("edit-share-field", "Edit Experience ShareSheet metadata fields."),
            new("publish-experience", "Package and publish the skill bundle to posts and marketplace."),
            new("select-skill-tab", "Switch the active skill studio tab (code, spec, or split)."),
            new("approve-skill", "Approve and hot-mount a pending skill revision on ISkill."),
            new("set-sidebar-tab", "Switch Creator's sidebar between My Skills and Marketplace."),
            new("search-skills", "Filter skills or Marketplace skill packages by search query."),
            new("select-marketplace-skill", "Inspect a Marketplace skill package inside Creator."),
            new("install-marketplace-skill", "Review and install a Marketplace skill package into this brain."),
            new("uninstall-marketplace-skill", "Uninstall a Marketplace skill package from this brain."),
            new("pack-skill", "Export a verified .intochatskill bundle and EvalCertificate via ISkillPackager."),
            new("refresh-observatory", "Refresh BrainIntelligenceScorecard and EvalCertificate telemetry."),
        ],
        sideWidth: 340d);

    public new CreatorWorkspaceState State => base.State;

    public View Render() => PreviewView(State);

    protected override Node Render(CreatorWorkspaceState state)
        => CreatorView.RenderNode(
            state,
            state.ProjectedTopology,
            state.ProjectedApprovals,
            state.Inspection,
            state.ActiveTimelineHops,
            state.ProjectedSynapses,
            ActiveTransition,
            state.ProjectedDeployedUnits,
            new CreatorView.Children(
                Child<ITabStripControl, TabStripProps>,
                Child<ISliderControl, SliderProps>,
                Child<IQueryTableControl, QueryTableProps>,
                Child<ISearchBoxControl, SearchBoxProps>,
                IsAttached && Context.ClassOf("control.stepper") is not null ? Child<IStepperControl, StepperProps> : null));

    public async Task OnNavigatedTo(NavigationArrival<StudioNavArgs> arrival, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arrival);
        if (TryParseExportSkillInput(arrival.Args?.TargetId) is { } exportSkillId)
        {
            await OpenExportSkillPrefillAsync(exportSkillId);
            return;
        }
        var next = State.ApplyArrival(arrival.Args);
        if (next != State) { await Show(next); }
        await RefreshAsync();
        await InspectAsync();
    }

    public Rule CanNavigateFrom(NavigationDeparture departure)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return (State with { ScenarioInFlight = !_running.IsEmpty || State.ScenarioInFlight }).CanDepart(departure.Force);
    }

    public Task OnNavigatedFrom(NavigationDeparture departure, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(departure);
        return Task.CompletedTask;
    }

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.GraphModeKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.ViewportKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.InspectorTabsKey);
        await FollowChild<ITabStripControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.SkillTabsKey);
        if (Context.ClassOf("control.stepper") is not null)
        {
            await FollowChild<IStepperControl, DigitalBrain.UI.Commands.SelectionChanged>(CreatorView.ExportWizardStepperKey);
        }
        await FollowChild<ISliderControl, DigitalBrain.UI.Commands.ValueChanged>(CreatorView.ReplaySliderKey);
        await FollowChild<IQueryTableControl, DigitalBrain.UI.Commands.RowSelected>(CreatorView.InspectorSignalsKey);
        await RefreshAsync();
    }
}
