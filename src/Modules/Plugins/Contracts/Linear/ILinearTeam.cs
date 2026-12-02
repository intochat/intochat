using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin for a Linear team, keyed by team key (default <c>"INT"</c>).</summary>
[NeuronAlias("linear.team"), DefaultNeuronType("linear.team"), DefaultNeuronKey("INT")]
[Shareable]
public interface ILinearTeam
{
    /// <summary>Returns the current state of this Linear team twin.</summary>
    [ReadOnlyCall]
    Task<LinearTeamState> State(CancellationToken ct = default);

    /// <summary>Creates a new issue in this Linear team, updates the twin graph, and emits <c>linear.issue.created</c>.</summary>
    Task<LinearIssueSummary> CreateIssue(
        string title,
        string description = "",
        string? project = null,
        string? milestone = null,
        string? parentId = null,
        int priority = 0,
        string[]? labels = null,
        CancellationToken ct = default);
}
