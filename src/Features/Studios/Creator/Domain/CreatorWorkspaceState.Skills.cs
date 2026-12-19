using DigitalBrain.Rules;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.UI;

namespace IntoChat.OS.Apps.Creator;

public sealed partial record CreatorWorkspaceState
{
    public Decision<CreatorWorkspaceState> SelectInspectorTab(
        [Sample("state", "source", "signals", "state-graph", "scenarios", "invalid")] string tab)
    {
        if (Decision.Check("select-inspector-tab", SupportedInspectorTab(tab)) is { } refusal)
        {
            return refusal;
        }

        var normalized = TryNormalizeInspectorTab(tab)!;
        return Decision.Accept(this with
        {
            InspectorTab = normalized,
            Status = $"Inspector · {FormatInspectorTabTitle(normalized)}",
        });
    }

    public Decision<CreatorWorkspaceState> SwitchCanvasMode(
        [Sample("skills", "brain", "state", "live", "invalid")] string mode)
    {
        if (Decision.Check("switch-canvas-mode", SupportedCanvasMode(mode)) is { } refusal)
        {
            return refusal;
        }

        if (IsSkillsLens(mode))
        {
            return Decision.Accept(ClearSelection() with { Status = "Studio · Skills" });
        }

        var normalized = TryNormalizeCanvasMode(mode)!;
        return Decision.Accept(this with
        {
            CanvasMode = normalized,
            ShowStateGraph = normalized == "state",
            ShowTopologyLens = normalized is "brain" or "live" || ShowTopologyLens,
            ShareSheet = ShareSheet with { IsOpen = false },
            Status = $"Canvas · {normalized}",
        });
    }

    public Decision<CreatorWorkspaceState> StepTimeline(
        [Sample("next", "prev", "toggle", "stop")] string cursorArg,
        [Sample(0, 4)] int eventCount)
    {
        var clean = cursorArg?.Trim() ?? string.Empty;
        if (clean is "stop" or "live")
        {
            return Decision.Accept(this with
            {
                ReplayCursor = null,
                ReplayStepCount = Math.Max(0, eventCount),
                Status = ReplayScript.FormatCursorReadout(null, Math.Max(0, eventCount)),
            });
        }

        if (Decision.Check("step-timeline", RequiresTimelineEvents(eventCount)) is { } refusal)
        {
            return refusal;
        }

        var nextCursor = ReplayScript.Move(ReplayCursor, clean, eventCount);
        return Decision.Accept(this with
        {
            ReplayCursor = nextCursor,
            ReplayStepCount = eventCount,
            Status = ReplayScript.FormatCursorReadout(nextCursor, eventCount),
        });
    }

    public Decision<CreatorWorkspaceState> ValidateUnitSelection()
        => Decision.Check("unit-action", RequiresSelectedNode) ?? Decision.Accept(this);

    [IgnoreExplore]
    public CreatorWorkspaceState SelectBehavior(string scriptId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scriptId);
        return ClearSelection() with
        {
            SelectedBehaviorId = scriptId.Trim(),
            Status = $"Skill · {scriptId.Trim()}",
        };
    }

    [IgnoreExplore]
    public CreatorWorkspaceState SetSkillTab(string? tab)
    {
        var normalized = tab?.Trim().ToLowerInvariant() switch
        {
            "spec" or "feature" or "test" or "bdd" => "spec",
            "split" or "side-by-side" or "both" => "split",
            _ => "code",
        };
        return this with { SkillTab = normalized };
    }

    [IgnoreExplore]
    public CreatorWorkspaceState UpsertBehavior(CreatorBehaviorEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var nextList = new List<CreatorBehaviorEntry>(Behaviors.Length + 1);
        var replaced = false;
        foreach (var existing in Behaviors)
        {
            if (string.Equals(existing.ScriptId, entry.ScriptId, StringComparison.Ordinal)) { nextList.Add(entry); replaced = true; }
            else { nextList.Add(existing); }
        }
        if (!replaced) { nextList.Add(entry); }
        return this with { Behaviors = [.. nextList] };
    }

    [IgnoreExplore]
    public CreatorWorkspaceState SelectSelection(Selection? selection, int stepCount = 0)
    {
        var defaultTab = selection?.Kind is Selection.Pulse or Selection.Edge ? "signals" : InspectorTab;
        return this with
        {
            Selected = selection,
            ShowTopologyLens = selection is not null || ShowTopologyLens,
            TraceId = selection?.Kind == Selection.Pulse ? selection.Id : TraceId,
            InspectorTab = defaultTab,
            ReplayCursor = null,
            ReplayStepCount = Math.Max(0, stepCount),
            Transcript = null,
            SelectedSourceFile = null,
            ShareSheet = ShareSheet with { IsOpen = false },
        };
    }
}
