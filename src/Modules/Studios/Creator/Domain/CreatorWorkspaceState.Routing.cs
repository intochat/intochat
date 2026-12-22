using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Creator;

public sealed partial record CreatorWorkspaceState
{
    [IgnoreExplore]
    public CreatorWorkspaceState OpenInput(string? rawInput)
    {
        var input = rawInput?.Trim() ?? string.Empty;
        if (IsSkillsLens(input)) { return ClearSelection() with { Status = "Studio · Skills" }; }
        if (input.StartsWith("trace/", StringComparison.Ordinal) && input["trace/".Length..].Trim() is { Length: > 0 } traceId)
        {
            return SelectSelection(new Selection(Selection.Pulse, traceId)) with { TraceId = traceId };
        }
        if (input.StartsWith("behavior:", StringComparison.Ordinal) && input["behavior:".Length..].Trim() is { Length: > 0 } behaviorId)
        {
            return SelectBehavior(behaviorId);
        }
        return input.Length > 0 && Selection.Parse(input) is { } selected
            ? this with { Selected = selected, ShowTopologyLens = true, ReplayCursor = null, ShareSheet = ShareSheet with { IsOpen = false } }
            : this;
    }

    [IgnoreExplore]
    public CreatorWorkspaceState ApplyArrival(StudioNavArgs? args)
    {
        if (args is null) { return this; }
        var next = this;
        if (!string.IsNullOrWhiteSpace(args.TargetId)) { next = next.OpenInput(args.TargetId); }
        if (!string.IsNullOrWhiteSpace(args.FlowId)) { next = next.SelectRun(args.FlowId!); }
        var modeCandidate = args.Mode ?? args.Lens;
        if (!string.IsNullOrWhiteSpace(modeCandidate)) { next = ApplyArrivalMode(next, modeCandidate); }
        return !string.IsNullOrWhiteSpace(args.FilePath) ? next.SetSourceFile(args.FilePath) : next;
    }

    private static CreatorWorkspaceState ApplyArrivalMode(CreatorWorkspaceState state, string modeCandidate)
    {
        if (IsSkillsLens(modeCandidate)) { return state.ClearSelection() with { Status = "Studio · Skills" }; }
        if (TryNormalizeCanvasMode(modeCandidate) is { } canvasMode) { return state.SetCanvasMode(canvasMode); }
        return TryNormalizeInspectorTab(modeCandidate) is { } tab ? state with { InspectorTab = tab } : state;
    }

    [IgnoreExplore]
    public CreatorWorkspaceState SetCanvasMode(string? mode)
    {
        if (IsSkillsLens(mode)) { return ClearSelection() with { Status = "Studio · Skills" }; }
        var normalized = TryNormalizeCanvasMode(mode) ?? "brain";
        return this with
        {
            CanvasMode = normalized,
            ShowStateGraph = normalized == "state",
            ShowTopologyLens = normalized is "brain" or "live" || ShowTopologyLens,
            ShareSheet = ShareSheet with { IsOpen = false },
        };
    }

    [IgnoreExplore]
    public CreatorWorkspaceState SetPreviewViewport(string? viewport)
        => this with
        {
            PreviewViewport = viewport?.Trim().ToLowerInvariant() switch { "720" => "720", "390" => "390", _ => "fill" }
        };

    [IgnoreExplore]
    public CreatorWorkspaceState SetSourceFile(string? fileName)
        => this with { SelectedSourceFile = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim(), InspectorTab = "source" };

    [IgnoreExplore]
    public CreatorWorkspaceState StepReplay(string? cursorArg, int stepCount)
    {
        var normalizedCount = Math.Max(0, stepCount);
        var nextCursor = normalizedCount > 0 ? ReplayScript.Move(ReplayCursor, cursorArg, normalizedCount) : null;
        return this with { ReplayCursor = nextCursor, ReplayStepCount = normalizedCount, Status = ReplayScript.FormatCursorReadout(nextCursor, normalizedCount) };
    }

    public static bool IsSkillsLens(string? mode)
        => mode?.Trim().ToLowerInvariant() is "skills" or "workbench" or "studio";

    public static string? TryNormalizeInspectorTab(string? tab) => tab?.Trim().ToLowerInvariant() switch
    {
        "state" or "properties" => "state",
        "source" or "code" => "source",
        "signals" or "trace" or "events" => "signals",
        "state-graph" or "stategraph" or "graph" => "state-graph",
        "scenarios" or "scenario" => "scenarios",
        _ => null,
    };

    public static string? TryNormalizeCanvasMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
    {
        "brain" or "topology" or "flow" => "brain",
        "state" or "state-graph" or "accordant" => "state",
        "live" or "preview" => "live",
        _ => null,
    };

    public static string FormatInspectorTabTitle(string tab) => tab switch
    {
        "source" => "Source",
        "signals" => "Signals",
        "state-graph" => "State Graph",
        "scenarios" => "Scenarios",
        _ => "State",
    };
}
