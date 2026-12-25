using System.Runtime.CompilerServices;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;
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
    private readonly IModelRoleClients? _roleClients;

    [ActivatorUtilitiesConstructor]
    public Assistant(
        AssistantTurnPipeline pipeline,
        IChatClient? chatClient = null,
        IModelRoleClients? roleClients = null)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _chatClient = chatClient;
        _roleClients = roleClients;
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
        using var scoped = await ResolveTurnClientAsync(brainId, request.Model, ct);
        var effectiveClient = scoped?.Client ?? _chatClient;
        var turn = await _pipeline.ExecuteTurnAsync(
            new ResonanceTurnRequest(
                BrainId: brainId,
                Prompt: request.Prompt,
                Instructions: request.Instructions,
                RequiredCapabilities: request.ToolSources,
                ChatClient: effectiveClient),
            ct);

        return new AgentAskResult(
            Answer: turn.ReplyText,
            ModelId: turn.ModelId,
            ToolsCalled: turn.Receipt.ActiveSkillIds,
            Receipt: turn.Receipt);
    }

    public async IAsyncEnumerable<AssistantTurnEvent> StreamAsk(
        AgentAskRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brainId = ResolveBrainId();
        using var scoped = await ResolveTurnClientAsync(brainId, request.Model, ct);
        var effectiveClient = scoped?.Client ?? _chatClient;
        await foreach (var ev in _pipeline.StreamTurnAsync(
            new ResonanceTurnRequest(
                BrainId: brainId,
                Prompt: request.Prompt,
                Instructions: request.Instructions,
                RequiredCapabilities: request.ToolSources,
                ChatClient: effectiveClient),
            ct))
        {
            yield return ev;
        }
    }

    private async Task<IModelRoleClient?> ResolveTurnClientAsync(string brainId, string? model, CancellationToken ct)
    {
        if (_roleClients is null) { return null; }
        if (string.IsNullOrWhiteSpace(model) && _chatClient is not null) { return null; }

        var request = string.IsNullOrWhiteSpace(model)
            ? null
            : new ModelRoleClientRequest(new ModelSelection(model));
        try
        {
            return await _roleClients.ResolveAsync(new BrainId(brainId), ModelRole.Chat, request, ct);
        }
        catch (NoProviderConfiguredException) when (_chatClient is not null)
        {
            return null;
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
