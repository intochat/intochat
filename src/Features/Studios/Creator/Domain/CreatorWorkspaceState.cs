using System.Text.Json.Serialization;
using DigitalBrain.Rules;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Approvals;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Creator;

public sealed partial record CreatorWorkspaceState(
    Selection? Selected,
    string? TraceId,
    long? ReplayCursor,
    string InspectorTab,
    string CanvasMode,
    string PreviewViewport,
    string Status)
{
    public static readonly string[] InspectorTabIds = ["state", "source", "signals", "state-graph", "scenarios"];
    public static readonly string[] CanvasModeIds = ["brain", "state", "live"];
    public static readonly string[] StudioLensIds = ["skills", "brain", "state"];
    public static readonly string[] SkillTabIds = ["code", "spec", "split"];

    public CreatorWorkspaceState() : this(null, null, null, "state", "brain", "fill", "Ready") { }

    public string? Transcript { get; init; }
    public string? ActiveRunId { get; init; }
    public string? SelectedSourceFile { get; init; }
    public int ReplayStepCount { get; init; }
    public bool ShowStateGraph { get; init; }
    public bool ShowTopologyLens { get; init; }
    public bool ScenarioInFlight { get; init; }
    public Inspection Inspection { get; init; } = Inspection.None;

    public string SkillSearchQuery { get; init; } = string.Empty;
    public string? SelectedBehaviorId { get; init; } = CreatorBehaviorCatalog.DefaultRouterId;
    public string SkillTab { get; init; } = "code";
    public CreatorBehaviorEntry[] Behaviors { get; init; } = [];
    public bool ShowScriptEditor { get; init; } = true;
    public bool ShowTelemetryDrawer { get; init; }
    public CreatorScenarioRunReport? LastScenarioRun { get; init; }
    public CreatorShareSheetState ShareSheet { get; init; } = new();
    public string? PendingMountConsentPlanId { get; init; }
    public string? PendingMountConsentScriptId { get; init; }

    [JsonIgnore]
    public BrainTopology ProjectedTopology { get; init; } = new([], []);

    [JsonIgnore]
    public Approval[] ProjectedApprovals { get; init; } = [];

    [JsonIgnore]
    public CreatorSynapseDefinition[] ProjectedSynapses { get; init; } = [];

    [JsonIgnore]
    public DeployedSource[] ProjectedDeployedUnits { get; init; } = [];

    [JsonIgnore]
    public CreatorObservatorySummary Observatory { get; init; } = CreatorObservatorySummary.Empty;

    [JsonIgnore]
    public TraceHop[] ActiveTimelineHops => Inspection.Hops;

    [JsonIgnore]
    public bool IsReplayActive => ReplayCursor is not null;

    [JsonIgnore]
    public string ActiveStudioLens
        => ShowStateGraph || CanvasMode == "state"
            ? "state"
            : (IsSkillsWorkbenchActive ? "skills" : "brain");

    [JsonIgnore]
    public CreatorBehaviorEntry? ActiveBehavior
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SelectedBehaviorId))
            {
                return Behaviors.FirstOrDefault();
            }

            return Array.Find(Behaviors, b => string.Equals(b.ScriptId, SelectedBehaviorId, StringComparison.Ordinal))
                ?? Behaviors.FirstOrDefault();
        }
    }

    [Invariant("ReplayCursor is null (live) or within non-negative timeline bounds."), JsonIgnore]
    public bool ValidReplayCursor =>
        ReplayCursor is null || (ReplayCursor >= 0 && (ReplayStepCount == 0 || ReplayCursor < ReplayStepCount));

    [Invariant("InspectorTab is one of the 5 canonical Creator inspector tabs."), JsonIgnore]
    public bool ValidInspectorTab =>
        InspectorTab is "state" or "source" or "signals" or "state-graph" or "scenarios";

    [Invariant("CanvasMode is brain, state, or live."), JsonIgnore]
    public bool ValidCanvasMode =>
        CanvasMode is "brain" or "state" or "live";

    [Invariant("PreviewViewport is fill, 720, or 390."), JsonIgnore]
    public bool ValidPreviewViewport =>
        PreviewViewport is "fill" or "720" or "390";

    [Invariant("ShowStateGraph flag stays synchronized with state CanvasMode."), JsonIgnore]
    public bool ConsistentStateGraphFlag =>
        ShowStateGraph == (CanvasMode == "state");

    [Invariant("ShareSheet step stays within 1..3."), JsonIgnore]
    public bool ValidShareSheetStep =>
        ShareSheet.Step is >= 1 and <= 3;

    [Invariant("SkillTab is code, spec, or split."), JsonIgnore]
    public bool ValidSkillTab =>
        SkillTab is "code" or "spec" or "split";

    [JsonIgnore]
    public bool IsSkillsWorkbenchActive =>
        Selected is null
        && !ShowStateGraph
        && !ShowTopologyLens
        && CanvasMode == "brain"
        && Inspection.Hops.Length == 0;

    [JsonIgnore]
    public Rule RequiresSelectedNode => Decision.Rule(
        "requires_selected_node",
        Selected,
        static s => s is not { Kind: Selection.Node },
        "Select a unit or app node in the graph first.");

    public Rule CanDepart(bool force = false) => Decision.Rule(
        "scenario_run_in_progress",
        (ScenarioInFlight, force),
        static x => x.ScenarioInFlight && !x.force,
        "Wait for the active scenario verification run to finish before leaving Creator.");

    public static Rule RequiresTimelineEvents(int eventCount) => Decision.Rule(
        "empty_timeline",
        eventCount,
        static n => n <= 0,
        "No recorded signal events are loaded for time-travel.");

    public static Rule SupportedInspectorTab(string? tab) => Decision.Rule(
        "invalid_inspector_tab",
        tab,
        static t => TryNormalizeInspectorTab(t) is null,
        "Inspector tab must be state, source, signals, state-graph, or scenarios.");

    public static Rule SupportedCanvasMode(string? mode) => Decision.Rule(
        "invalid_canvas_mode",
        mode,
        static m => TryNormalizeCanvasMode(m) is null && !IsSkillsLens(m),
        "Studio mode must be skills, brain, state, or live.");

    public CreatorWorkspaceState SelectNode([Sample("local/ctr/default")] string nodeId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nodeId);
        var parsed = Selection.Parse(nodeId);
        return this with
        {
            Selected = parsed,
            ShowTopologyLens = true,
            ShareSheet = ShareSheet with { IsOpen = false },
            Transcript = null,
            SelectedSourceFile = null,
            ReplayCursor = null,
            ReplayStepCount = 0,
            Status = $"Selected {parsed?.Id ?? nodeId}",
        };
    }

    public CreatorWorkspaceState SelectRun([Sample("run-1")] string runId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        return this with
        {
            ActiveRunId = runId.Trim(),
            Status = $"Inspecting flow {runId.Trim()}",
        };
    }

    public CreatorWorkspaceState ToggleStateGraph()
    {
        var nextShow = !ShowStateGraph;
        return this with
        {
            ShowStateGraph = nextShow,
            CanvasMode = nextShow ? "state" : "brain",
            ShareSheet = ShareSheet with { IsOpen = false },
            Status = nextShow ? "Showing Accordant State Graph" : "Showing Live Brain Topology",
        };
    }

    public CreatorWorkspaceState ClearSelection() => this with
    {
        Selected = null,
        ShowTopologyLens = false,
        ShowStateGraph = false,
        CanvasMode = "brain",
        Inspection = Inspection.None,
        ActiveRunId = null,
        Transcript = null,
        SelectedSourceFile = null,
        ReplayCursor = null,
        ReplayStepCount = 0,
        ShareSheet = ShareSheet with { IsOpen = false },
        Status = "Ready",
    };
}
