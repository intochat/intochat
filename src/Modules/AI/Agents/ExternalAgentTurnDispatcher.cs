using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Cli;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class ExternalAgentTurnDispatcher
{
    public static string ConversationNeuronKey(string conversation)
        => $"{IAntigravityAgent.DefaultKey}/{conversation}";

    public static async IAsyncEnumerable<AgentTurnEvent> RunAntigravityAsync(
        IServiceProvider services,
        BrainId brain,
        TurnPlan plan,
        ResolvedModel resolved,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var proxies = services.GetRequiredService<INeuronProxies>();
        var neuronId = new NeuronId(brain, IAntigravityAgent.TypeName, ConversationNeuronKey(plan.Conversation));
        var agent = proxies.Get<IAntigravityAgent>(neuronId);
        var prompt = string.Join("\n", plan.Input.Content.OfType<AiText>().Select(static t => t.Text));
        var reply = await agent.Ask(
            new AgentTurn(prompt, Model: resolved.Model, Effort: resolved.Reasoning),
            ct).ConfigureAwait(false);

        if (!reply.Succeeded)
        {
            var detail = string.IsNullOrWhiteSpace(reply.StandardError) ? reply.Text : reply.StandardError.Trim();
            yield return new AgentTurnEvent.TurnFailed(string.IsNullOrWhiteSpace(detail) ? "Antigravity CLI exited with an error." : detail)
            {
                Failure = AgentFailure.ProviderUnavailable,
            };
            yield break;
        }

        if (!string.IsNullOrEmpty(reply.Text))
        {
            yield return new AgentTurnEvent.TextChunk(reply.Text);
        }

        yield return new AgentTurnEvent.Completed([new AiMessage("assistant", [new AiText(reply.Text)])], Usage: null);
        yield return new AgentTurnEvent.Finished();
    }
}
