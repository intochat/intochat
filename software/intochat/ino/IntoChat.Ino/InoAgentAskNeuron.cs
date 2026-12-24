using IntoChat.Modules.AI.Agents;
using IntoChat.UI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Ino;

[GenerateSerializer, Alias("ino.agent-ask.state")]
public sealed class InoAgentAskState
{
    [Id(0)] public string? LastAnswer { get; set; }
    [Id(1)] public string? LastModelId { get; set; }
    [Id(2)] public int TurnCount { get; set; }
}

internal interface IAgentAskGrain : IAgentAsk, IGrainWithStringKey;

[GrainType("ai.ask")]
public sealed class InoAgentAskNeuron : AggregateGrainBase<InoAgentAskState>, IAgentAskGrain
{
    private readonly ResonanceTurnPipeline _pipeline;
    private readonly IChatClient? _chatClient;

    [ActivatorUtilitiesConstructor]
    public InoAgentAskNeuron(
        [PersistentState("ino-agent-ask", "brain-state")] IPersistentState<InoAgentAskState> state,
        ResonanceTurnPipeline pipeline,
        IChatClient? chatClient = null)
        : base(state)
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
        await Store(State).ConfigureAwait(true);

        return new AgentAskResult(
            Answer: turn.ReplyText,
            ModelId: turn.ModelId,
            ToolsCalled: turn.Receipt.ActiveSkillIds);
    }
}
