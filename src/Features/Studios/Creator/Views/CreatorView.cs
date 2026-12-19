using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.UI;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.Creator;

public static class CreatorView
{
    public const string App = "creator";
    public const string ToggleStateGraphTarget = "view:state-graph";

    public const string GraphModeKey = "creator-graph-mode";
    public const string ViewportKey = "creator-viewport";
    public const string SkillTabsKey = "creator-skill-tabs";

    public const string ReplaySliderKey = "creator-replay";
    public const string InspectorTabsKey = "creator-inspector-tabs";
    public const string InspectorSignalsKey = "creator-signals";
    public const string ExportWizardStepperKey = "creator-export-stepper";

    public sealed record Children(
        Func<string, TabStripProps, Node> TabStrip,
        Func<string, SliderProps, Node> Slider,
        Func<string, QueryTableProps, Node> Table,
        Func<string, SearchBoxProps, Node>? SearchBox = null,
        Func<string, StepperProps, Node>? Stepper = null);

    public static View Render(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        Inspection inspection,
        IReadOnlyList<TraceHop>? timelineHops = null,
        CreatorSynapseDefinition[]? synapses = null,
        string transition = "",
        DeployedSource[]? deployedUnits = null,
        Children? children = null)
        => new("Creator", RenderNode(state, topology, approvals, inspection, timelineHops ?? inspection.Hops, synapses, transition, deployedUnits, children));

    public static Node RenderNode(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        CreatorSynapseDefinition[]? synapses = null,
        string transition = "",
        DeployedSource[]? deployedUnits = null,
        Children? children = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(approvals);
        ArgumentNullException.ThrowIfNull(inspection);
        ArgumentNullException.ThrowIfNull(timelineHops);

        var isSkillsStudio = IsSkillsStudioView(state, timelineHops);
        var toolbar = TopToolbar(state, timelineHops, children, isSkillsStudio);
        var left = LeftPane(state, topology, approvals, synapses, deployedUnits, isSkillsStudio, children);
        var center = CenterPane(state, topology, inspection, timelineHops, children, isSkillsStudio);
        var right = isSkillsStudio && approvals.Length == 0 ? null : CreatorInspector.Render(state, inspection, timelineHops, approvals, children);
        return AppShell("creator-shell", left, center, toolbar, right, automationName: "Creator Skills Studio", transition: transition);
    }

    public static Node TopToolbar(
        CreatorWorkspaceState state,
        IReadOnlyList<TraceHop> timelineHops,
        Children? children = null,
        bool isSkillsStudio = false)
        => CreatorViewCanvas.TopToolbar(state, timelineHops, children, isSkillsStudio);

    internal static Node TelemetryDrawer(CreatorWorkspaceState state, string? scriptId, string? experienceId)
        => CreatorViewCanvas.TelemetryDrawer(state, scriptId, experienceId);

    public static SliderProps ReplaySliderOf(CreatorWorkspaceState state, int stepCount)
        => CreatorViewCanvas.ReplaySliderOf(state, stepCount);

    public static Node LeftPane(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Approval[] approvals,
        CreatorSynapseDefinition[]? synapses = null,
        DeployedSource[]? deployedUnits = null,
        bool isSkillsStudio = false,
        Children? controls = null)
        => CreatorViewSidebar.Render(state, topology, approvals, synapses, deployedUnits, isSkillsStudio, controls);

    public static Node CenterPane(
        CreatorWorkspaceState state,
        BrainTopology topology,
        Inspection inspection,
        IReadOnlyList<TraceHop> timelineHops,
        Children? children = null,
        bool? isSkillsStudioOverride = null)
        => CreatorViewCanvas.CenterPane(state, topology, inspection, timelineHops, children, isSkillsStudioOverride);

    internal static string HumanizeSignalSubtitle(string signalAlias)
        => CreatorViewSidebar.HumanizeSignalSubtitle(signalAlias);

    internal static bool IsSkillsStudioView(CreatorWorkspaceState state, IReadOnlyList<TraceHop> timelineHops)
        => state.Selected is null
           && !state.ShowStateGraph
           && !state.ShowTopologyLens
           && state.CanvasMode == "brain"
           && timelineHops.Count == 0;
}
