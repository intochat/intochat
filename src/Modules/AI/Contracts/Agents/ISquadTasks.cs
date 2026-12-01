using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>One background task a squad lead hands out: a title for the board and the goal the worker pursues.</summary>
public sealed record SquadTaskRequest(string Title, string Goal, string[]? Contracts = null);

/// <summary>A task on the conversation's board and the worker flow that runs it.</summary>
public sealed record SquadTaskStarted(string TaskId, string FlowId, string Title);

public sealed record SquadFanOut(string ConversationId, SquadTaskStarted[] Started);

/// <summary>
/// Parallel squad work: a lead (or the assistant) starts several background task workers at once, each on the calling conversation's
/// <c>ITasks</c> board, and each worker posts its result back into that conversation when it ends. The conversation is the
/// kernel-stamped one of the calling turn, never an argument, and must be an owner-trusted thread of the caller's brain.
/// </summary>
[NeuronAlias("squad.tasks"), DefaultNeuronType("squad.tasks"), DefaultNeuronKey(DefaultKey)]
[Description("Starts parallel background task workers for the current owner-trusted conversation and reports each result back into it.")]
public interface ISquadTasks
{
    const string DefaultKey = "squad/tasks";
    const int MaxParallel = 8;

    [Description("Fan out up to 8 independent tasks to parallel background workers linked to this conversation's task board. Each result is posted back here when its worker ends.")]
    Task<SquadFanOut> FanOut(SquadTaskRequest[] tasks);
}
