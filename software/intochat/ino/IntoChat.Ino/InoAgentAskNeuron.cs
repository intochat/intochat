using IntoChat.Modules.AI.Agents;
using IntoChat.Neurons;
using Microsoft.Extensions.AI;

namespace IntoChat.Ino;

[GenerateSerializer, Alias("ino.agent-ask.state")]
public sealed class InoAgentAskState
{
    [Id(0)] public string? LastAnswer { get; set; }
    [Id(1)] public string? LastModelId { get; set; }
    [Id(2)] public int TurnCount { get; set; }
}

[Neuron("ai.ask")]
public sealed class InoAgentAskNeuron : Neuron<InoAgentAskState>, IAgentAsk
{
    private readonly ResonanceTurnPipeline _pipeline;
    private readonly IChatClient? _chatClient;

    public InoAgentAskNeuron(ResonanceTurnPipeline pipeline, IChatClient? chatClient = null)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _chatClient = chatClient;
    }

    public async Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null)
    {
        var result = await AskAgent(new AgentAskRequest(
            Prompt: question,
            Instructions: instructions,
            ToolSources: toolSources,
            Model: model)).ConfigureAwait(true);
        return result.Answer;
    }

    public async Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var turn = await _pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: Id.Brain.Value,
                Prompt: request.Prompt,
                Instructions: request.Instructions,
                RequiredCapabilities: request.ToolSources,
                ChatClient: _chatClient),
            ct).ConfigureAwait(true);

        State.LastAnswer = turn.ReplyText;
        State.LastModelId = turn.ModelId;
        State.TurnCount++;

        return new AgentAskResult(
            Answer: turn.ReplyText,
            ModelId: turn.ModelId,
            ToolsCalled: turn.Receipt.ActiveSkillIds);
    }
}
