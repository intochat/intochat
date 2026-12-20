using DigitalBrain;
using DigitalBrain.Neurons;

namespace IntoChat.OS.Modules.AI.Agents;

[Neuron("ai.runtime"), StatelessNeuron]
internal sealed class AgentRuntimeNeuron : DigitalBrain.Neurons.Neuron, IAgentRuntime
{
    public Task<AgentTurnOutcome> ExecuteConversationTurnAsync(AgentTurnRequest request, CancellationToken ct = default)
        => Brain.Get<IAgentTurnEngine>(IAgentTurnEngine.DefaultKey).ExecuteTurnAsync(request, ct);

    public Task<AgentAskResult> ExecuteBoundedStepAsync(AgentAskRequest request, string? idempotencyKey = null, CancellationToken ct = default)
    {
        var askKey = string.IsNullOrWhiteSpace(idempotencyKey) ? $"step-{Guid.NewGuid():N}" : idempotencyKey.Trim();
        return Brain.Get<IAgentAsk>(new NeuronId(Id.Brain, "ai.ask", askKey)).AskAgent(request, ct);
    }

    public Task CancelTurnAsync(string replyId)
        => Brain.Get<IAgentTurnEngine>(IAgentTurnEngine.DefaultKey).CancelTurnAsync(replyId);
}
