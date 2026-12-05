using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin for a Linear project, keyed by project slug.</summary>
[NeuronAlias("linear.project"), DefaultNeuronType("linear.project")]
[Shareable]
public interface ILinearProject
{
    /// <summary>Returns the current state of this Linear project twin.</summary>
    [ReadOnlyCall]
    Task<LinearProjectState> State(CancellationToken ct = default);

    /// <summary>Ensures a milestone with <paramref name="name"/> exists on this project.</summary>
    Task<LinearMilestoneSummary> EnsureMilestone(string name, string description = "", CancellationToken ct = default);

    /// <summary>Returns issues belonging to this project, optionally filtered by <paramref name="milestone"/> and <paramref name="status"/>.</summary>
    [ReadOnlyCall]
    Task<LinearIssueSummary[]> Issues(string? milestone = null, string? status = null, CancellationToken ct = default);
}
