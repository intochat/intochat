using System.Runtime.CompilerServices;
using IntoChat.Modules.AI.Agents;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Assistant;

[StatelessWorker]
[GrainType("ai.ask")]
public sealed class Assistant : Grain, IAgentAsk
{
    private readonly AssistantTurnPipeline _pipeline;
    private readonly IChatClient? _chatClient;

    [ActivatorUtilitiesConstructor]
    public Assistant(
        AssistantTurnPipeline pipeline,
        IChatClient? chatClient = null)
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
            Model: model));
        return result.Answer;
    }

    public async Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brainId = ResolveBrainId();
        var turn = await _pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: brainId,
                Prompt: request.Prompt,
                Instructions: request.Instructions,
                RequiredCapabilities: request.ToolSources,
                ChatClient: _chatClient),
            ct);

        return new AgentAskResult(
            Answer: turn.ReplyText,
            ModelId: turn.ModelId,
            ToolsCalled: turn.Receipt.ActiveSkillIds);
    }

    public async IAsyncEnumerable<AssistantTurnEvent> StreamAsk(
        AgentAskRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brainId = ResolveBrainId();
        await foreach (var ev in _pipeline.StreamTurnAsync(
            new ResonanceTurnRequest(
                BrainId: brainId,
                Prompt: request.Prompt,
                Instructions: request.Instructions,
                RequiredCapabilities: request.ToolSources,
                ChatClient: _chatClient),
            ct))
        {
            yield return ev;
        }
    }

    private string ResolveBrainId()
    {
        if (GrainContext is null)
        {
            return "owner";
        }

        var rawKey = this.GetPrimaryKeyString();
        if (NeuronId.TryParse(rawKey, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed.Brain.Value;
        }

        var colon = rawKey.IndexOf(':');
        return colon > 0 ? rawKey[..colon] : "owner";
    }
}
