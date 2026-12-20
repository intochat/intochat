using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Shared bounded-step execution runner backing both <see cref="IAgentRuntime"/> and <see cref="IAgentAsk"/>.
/// Eliminates duplicate <see cref="TurnPlan"/> + <see cref="AgentTurnLoop"/> setup across bounded and conversational turns.
/// </summary>
internal static class ScopedAgentStepRunner
{
    public static async Task<(string Answer, string? ModelId, string[] ToolsCalled)> RunAsync(
        IServiceProvider services,
        ILoggerFactory? loggerFactory,
        Caller? caller,
        string brainId,
        string conversationKey,
        string runId,
        string instructions,
        string question,
        string? model,
        string[] contracts,
        string[]? toolSources,
        IReadOnlyList<AIFunction> onlyTools,
        string? memoryScope,
        int maxSteps,
        CancellationToken ct)
    {
        var plan = new TurnPlan(
            brainId,
            conversationKey,
            runId,
            [],
            null,
            new AiMessage("user", [new AiText(question)]),
            instructions,
            [],
            string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model),
            null,
            maxSteps,
            Streaming: false)
        {
            AgentName = "ai.runtime",
            RequestedContracts = contracts.Length > 0 ? contracts : null,
            ToolSources = contracts.Length > 0 && toolSources is { Length: > 0 } ? toolSources : null,
            OnlyTools = contracts.Length == 0 && onlyTools.Count > 0 ? onlyTools : null,
            MemoryScopeKey = memoryScope,
        };

        var runner = new AgentTurnLoop(services, logger: loggerFactory?.CreateLogger<AgentTurnLoop>(), loggerFactory: loggerFactory);
        var edge = services.GetService<EdgeAuthority>();
        var text = new StringBuilder();
        var calledTools = new List<string>();
        string? selectedModel = model;
        AgentTurnEvent.TurnFailed? failure = null;

        await using var enumerator = runner.Run(plan, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            bool moved;
            using (edge is not null && caller is not null ? edge.Enter(caller) : null)
            {
                moved = await enumerator.MoveNextAsync();
            }

            if (!moved)
            {
                break;
            }

            switch (enumerator.Current)
            {
                case AgentTurnEvent.ModelSelected s when !string.IsNullOrWhiteSpace(s.Model.Model):
                    selectedModel = s.Model.Model;
                    break;
                case AgentTurnEvent.ToolCompleted completed:
                    calledTools.Add(completed.Name);
                    break;
                case AgentTurnEvent.TextChunk chunk:
                    text.Append(chunk.Content);
                    break;
                case AgentTurnEvent.TurnFailed failed:
                    failure = failed;
                    break;
            }
        }

        if (failure is not null)
        {
            throw new InvalidOperationException(failure.Message);
        }

        return (text.ToString().Trim(), selectedModel, [.. calledTools]);
    }
}
