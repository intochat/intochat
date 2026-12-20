using System.ComponentModel;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Agents;

[NeuronAlias("ai.runtime"), DefaultNeuronType("ai.runtime"), DefaultNeuronKey(DefaultKey)]
public interface IAgentRuntime
{
    const string DefaultKey = "default";

    [Interleaves, CallTimeout(900_000)]
    [Description("Execute a full stateful conversation turn through the unified Microsoft.Agents.AI execution pipeline.")]
    Task<AgentTurnOutcome> ExecuteConversationTurnAsync(AgentTurnRequest request, CancellationToken ct = default);

    [Interleaves, CallTimeout(600_000)]
    [Description("Execute a bounded, capability-scoped stateless or skill-delegated agent step through the unified runtime.")]
    Task<AgentAskResult> ExecuteBoundedStepAsync(AgentAskRequest request, string? idempotencyKey = null, CancellationToken ct = default);

    [Interleaves, OneWayCall]
    Task CancelTurnAsync(string replyId) => Task.CompletedTask;
}
