using DigitalBrain.Flows;

namespace IntoChat.OS.Modules.Apps.Flows;

// Runs stored while flow.engineer ran a nine-stage pipeline keep everything they did in EngineerRun (plan, ratification, leases,
// commits, build and live results, approval, publication); only their step names change. brainstorm-and-plan, prepare-worktree,
// implement-tasks, build-and-test and live-verify are work; approval-gate stays approval-gate (a pending approval keeps its plan
// id and its wait); push, pr and clean are publish, which skips whatever the publication already records. A run mid-work
// runs work again: it re-uses its worktrees and commits and seats @engineer to continue where the run stands.
internal static class EngineerStepMapping
{
    public const string Note = "Mapped a run stored under the nine-stage pipeline onto work, approval-gate and publish.";

    private static readonly string[] WorkStages = ["brainstorm-and-plan", "prepare-worktree", "implement-tasks", "build-and-test", "live-verify"];
    private static readonly string[] PublishStages = ["push", "pr", "clean"];

    public static bool IsLegacy(string? step) => step is not null && (WorkStages.Contains(step, StringComparer.Ordinal) || PublishStages.Contains(step, StringComparer.Ordinal));

    // The state with its steps renamed, or null when nothing is stored under an old name.
    public static FlowState<EngineerRun>? Map(FlowState<EngineerRun> state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!state.Done.Any(IsLegacy) && !IsLegacy(state.Current) && !IsLegacy(state.Waiting?.Step))
        {
            return null;
        }

        var done = state.Done.Where(static step => !IsLegacy(step)).ToList();
        var workDone = WorkStages.All(state.Done.Contains) || done.Contains(EngineerFlow.ApprovalGate) || state.Done.Any(PublishStages.Contains);
        if (workDone && !done.Contains(EngineerFlow.Work)) { done.Insert(0, EngineerFlow.Work); }
        if (PublishStages.All(state.Done.Contains) && !done.Contains(EngineerFlow.PublishStep)) { done.Add(EngineerFlow.PublishStep); }
        string[] ordered = [.. EngineerFlow.Names.Where(done.Contains)];

        var current = state.Current is { } step && IsLegacy(step) ? (PublishStages.Contains(step) ? EngineerFlow.PublishStep : EngineerFlow.Work) : state.Current;
        var waiting = state.Waiting;
        var status = state.Status;
        if (waiting is { Step: var waitingStep } && IsLegacy(waitingStep))
        {
            // The only wait the pipeline kept outside the approval gate was the plan ratification: the run waits for it again in
            // work, which seats nobody until a person ratified.
            waiting = null;
            current = null;
            status = state.Status == FlowStatus.Waiting ? FlowStatus.Running : state.Status;
        }

        return state with
        {
            Done = [.. ordered],
            Current = current,
            Waiting = waiting,
            Status = status,
        };
    }
}
