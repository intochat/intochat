using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Agents;

[GenerateSerializer, Alias("ai.ask-state")]
internal sealed record AgentAskState([property: Id(0)] string? Answer)
{
    public AgentAskState() : this((string?)null) { }
}

// The key is the caller's idempotency key: the answer is stored before it is returned, so a repeated ask (after a crash or a
// retry) returns the same text and the model is called once.
[Neuron("ai.ask")]
internal sealed class AgentAskNeuron(
    IModelInference inference,
    IServiceProvider? services = null,
    ILogger<AgentAskNeuron>? logger = null,
    ILoggerFactory? loggerFactory = null) : Neuron<AgentAskState>, IAgentAsk
{
    private const int MaxToolModelCalls = 8;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentAskNeuron>.Instance;

    public async Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null)
    {
        if (State.Answer is { } kept) { return kept; }
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        var tools = await ResolveToolsAsync(toolSources).ConfigureAwait(true);
        string answer;
        if (tools.Count > 0 && services?.GetService<ModelCatalog>() is not null)
        {
            answer = await AnswerWithToolsAsync(instructions, question, model, tools).ConfigureAwait(true);
        }
        else
        {
            var chosen = string.IsNullOrWhiteSpace(model) ? (ModelId?)null : new ModelId(model);
            answer = await ModelReply.Answer((request, ct) => inference.Generate(request, chosen, ct, Id.Brain.Value), instructions, question, CancellationToken.None).ConfigureAwait(true);
        }

        await Store(new AgentAskState(answer)).ConfigureAwait(true);
        return answer;
    }

    private async Task<IReadOnlyList<AIFunction>> ResolveToolsAsync(string[]? toolSources)
    {
        if (toolSources is not { Length: > 0 } || services is null)
        {
            return [];
        }

        var surface = services.GetService<NeuronSurface>();
        if (surface is null)
        {
            return [];
        }

        var normalized = NormalizeToolSources(toolSources, Id.Brain.Value);
        if (normalized.Length == 0)
        {
            return [];
        }

        try
        {
            var edge = services.GetService<EdgeAuthority>();
            return await ToolSourceTools.ForKeys(surface, normalized, edge, Id.FullKey(), CancellationToken.None, _logger).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            _logger.LogSwallowed(error, "resolving tool sources for ai.ask; falling back to plain model answer");
            return [];
        }
    }

    internal static string[] NormalizeToolSources(string[]? toolSources, string brainId)
    {
        if (toolSources is not { Length: > 0 })
        {
            return [];
        }

        var keys = new List<string>(toolSources.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in toolSources)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim();
            var qualified = trimmed;
            if (trimmed.StartsWith("connection/", StringComparison.Ordinal))
            {
                var segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (segments.Length == 3)
                {
                    qualified = ConnectionKeys.For(brainId, segments[1], segments[2]);
                }
            }
            if (seen.Add(qualified))
            {
                keys.Add(qualified);
            }
        }

        return [.. keys];
    }

    private async Task<string> AnswerWithToolsAsync(string? instructions, string question, string? model, IReadOnlyList<AIFunction> tools)
    {
        var plan = new TurnPlan(
            ScopeId: Id.Brain.Value,
            Conversation: Id.FullKey(),
            RunId: Id.Key,
            Transcript: [],
            Summary: null,
            Input: new AiMessage("user", [new AiText(question)]),
            Instructions: instructions ?? string.Empty,
            Contracts: [],
            Contexts: [],
            Model: string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model),
            Options: null,
            MaxModelCalls: MaxToolModelCalls,
            Streaming: false)
        {
            AgentName = "ai.ask",
            OnlyTools = tools,
        };

        var text = new StringBuilder();
        AgentTurnEvent.TurnFailed? failure = null;
        await foreach (var ev in new AgentTurnLoop(
            services!,
            logger: loggerFactory?.CreateLogger<AgentTurnLoop>(),
            loggerFactory: loggerFactory).Run(plan, CancellationToken.None).ConfigureAwait(true))
        {
            switch (ev)
            {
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

        return text.ToString().Trim();
    }
}
