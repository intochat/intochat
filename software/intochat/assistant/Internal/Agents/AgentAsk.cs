using System.Runtime.CompilerServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.Orleans;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Assistant.Internal.Agents;

[GenerateSerializer, Alias("assistant.agent-ask-state")]
internal sealed class AgentAskState
{
    [Id(0)] public AgentAskResult? LastResult { get; set; }
    [Id(1)] public string? LastPromptHash { get; set; }
}

[GrainType("ai.ask")]
internal sealed class AgentAsk(
    TurnPipeline pipeline,
    [PersistentState("agent-ask", "brain-state")] IPersistentState<AgentAskState> state)
    : Neuron<AgentAskState>(state), IAgentAsk
{
    public async Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null)
    {
        var result = await AskAgent(new AgentAskRequest(
            Prompt: question,
            Instructions: instructions,
            ToolSources: toolSources,
            Model: model));
        return result.Answer;
    }

    public async Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var promptHash = string.IsNullOrWhiteSpace(request.ResponseSchemaJson)
            ? request.Prompt
            : $"{request.Prompt}\0{request.ResponseSchemaJson}";
        if (State.LastResult is not null && string.Equals(State.LastPromptHash, promptHash, StringComparison.Ordinal))
        {
            return State.LastResult;
        }

        var handle = string.IsNullOrWhiteSpace(request.SpecialistHandle)
            ? IAgentDirectory.PrimaryAgentHandle
            : request.SpecialistHandle.Trim();
        var prompt = string.IsNullOrWhiteSpace(request.Instructions)
            ? request.Prompt
            : $"{request.Instructions.Trim()}\n\n{request.Prompt}";

        var turnReq = new AgentTurnRequested(
            ConversationId: $"ask:{Id.Key}",
            UserEntryId: Guid.NewGuid().ToString("N"),
            AgentHandle: handle,
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            Role: ModelRole.Medium,
            ExplicitModel: string.IsNullOrWhiteSpace(request.Model) ? null : new ModelId(request.Model),
            ResponseSchemaJson: request.ResponseSchemaJson);

        var gate = Get<IDecisionGate>(this.PeerId<IDecisionGate>(IDecisionGate.DefaultKey));
        var memory = Get<IMemory>(this.PeerId<IMemory>(IMemory.DefaultKey));
        var models = Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey));
        var res = await pipeline.ExecuteTurnAsync(
            Id.Brain,
            () => gate,
            () => memory,
            turnReq,
            [],
            sink: null,
            getModels: () => models,
            ct: ct);

        var askResult = new AgentAskResult(res.Text, res.ModelId);
        State.LastResult = askResult;
        State.LastPromptHash = promptHash;
        await Store(State);
        return askResult;
    }

    public async IAsyncEnumerable<AssistantTurnEvent> StreamAsk(
        AgentAskRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var result = await AskAgent(request, ct);
        yield return new AssistantTurnEvent(Id.Key, "text", result.Answer, result.ModelId);
    }
}
