using DigitalBrain.Access;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.Linear;

/// <summary>1:1 DDD Aggregate Twin for a single Linear issue, keyed by issue identifier (e.g. <c>"TEAM-42"</c>).</summary>
[NeuronAlias("linear.issue"), DefaultNeuronType("linear.issue")]
[Shareable]
public interface ILinearIssue
{
    /// <summary>Returns the current state of this Linear issue twin.</summary>
    [ReadOnlyCall]
    Task<LinearIssueState> State(CancellationToken ct = default);

    /// <summary>Transitions this issue to workflow state <paramref name="statusName"/> and emits <c>linear.issue.transitioned</c>.</summary>
    Task Transition(string statusName, CancellationToken ct = default);

    /// <summary>Updates issue title, description, or blocking relations and emits <c>linear.issue.updated</c>.</summary>
    Task UpdateSpec(string? title = null, string? description = null, string[]? addBlockedBy = null, CancellationToken ct = default);

    /// <summary>Assigns (or unassigns when null) this issue and emits <c>linear.issue.updated</c>.</summary>
    Task Assign(string? userOrAgent, CancellationToken ct = default);

    /// <summary>Adds a Markdown comment to this issue and emits <c>linear.comment.added</c>.</summary>
    Task Comment(string markdown, CancellationToken ct = default);
}
