using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Apps.Flows;

// The brain's door to engineering runs: it starts a flow.engineer run through the flows index, reads one as a summary, and passes
// a plan ratification or a candidate choice to the run. The flows index knows none of this; it only starts, lists and resumes flows.
// The commands interleave: they call the index and the run's flow neuron, and a run's step may be reading while they wait.
[NeuronAlias("engineer.runs"), DefaultNeuronType("engineer.runs"), DefaultNeuronKey(DefaultKey)]
public interface IEngineerRuns
{
    const string DefaultKey = "engineer/runs";

    // The flow type of an engineering run across 1..N worktrees (EngineerFlow): the one flow type engineering work runs on.
    const string EngineerFlow = "flow.engineer";

    // The durable PR review pipeline flow type (PrReviewFlow).
    const string PrReviewFlow = "flow.pr-review";

    static DigitalBrain.NeuronId Key(string brain) => new(new DigitalBrain.BrainId(brain), "engineer.runs", DefaultKey);

    [Interleaves]
    Task<EngineerRunSummary> StartEngineerRun(EngineerDelegationRequest request, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<EngineerRunSummary> InspectEngineerRun(string? flowId = null, CancellationToken ct = default);

    [Interleaves]
    Task<EngineerRunSummary> SelectEngineerCandidate(string flowId, int candidateIndex, CancellationToken ct = default);

    [Interleaves]
    Task<EngineerRunSummary> RatifyEngineerPlan(
        string flowId,
        string[]? approvedCleanupTargets = null,
        EngineerTaskSlice[]? slices = null,
        CancellationToken ct = default);
}

// What the flow.engineer neuron offers beyond IFlowStarter. IEngineerRuns calls it; the flows index does not.
public interface IEngineerFlow
{
    // Stops the run's in-flight workbench work at once (a build, a live check, an external harness) and refuses any further
    // workbench call, without waiting for the busy run; a person, the kernel or a module of the run's brain sends it, then cancels.
    [Interleaves]
    Task Abort(string reason);

    Task SelectCandidate(int candidateIndex);

    Task RatifyPlan(
        string[]? approvedCleanupTargets = null,
        EngineerTaskSlice[]? slices = null,
        string? ratifiedBy = null);
}
