using System.Text;
using IntoChat.Access;
using IntoChat.Capabilities.Connections;
using IntoChat.Host.Http.Surface;
using IntoChat.Contracts;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using MemoryScope = IntoChat.Modules.AI.Memory.MemoryScope;
using IntoChat.Neurons;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Agents;

[GenerateSerializer, Alias("ai.ask-state")]
internal sealed partial record AgentAskState(
    [property: Id(0)] string? Answer,
    [property: Id(1)] string? ModelId = null,
    [property: Id(2)] string[]? ToolsCalled = null)
{
    public AgentAskState() : this((string?)null) { }
}

[Neuron("ai.ask")]
internal sealed partial class AgentAskNeuron(
    IModelInference? inference = null,
    IServiceProvider? services = null,
    ILogger<AgentAskNeuron>? logger = null,
    ILoggerFactory? loggerFactory = null) : Neuron<AgentAskState>, IAgentAsk
{
    private const int DefaultMaxToolModelCalls = 8;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentAskNeuron>.Instance;

    public async Task<string> Ask(string instructions, string question, string? model = null, string[]? toolSources = null)
    {
        if (State.Answer is { } kept) { return kept; }
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var result = await AskAgent(new AgentAskRequest(question, Instructions: instructions, ToolSources: toolSources, Model: model, MaxSteps: DefaultMaxToolModelCalls));
        return result.Answer;
    }

    public async Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Answer is { } kept) { return new AgentAskResult(kept, State.ModelId, State.ToolsCalled); }
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var maxSteps = Math.Clamp(request.MaxSteps <= 0 ? DefaultMaxToolModelCalls : request.MaxSteps, 1, 32);
        var validatedContracts = await ValidateRequestedContractsAsync(request.Contracts, ct);
        var normalizedSources = NormalizeToolSources(request.ToolSources, Id.Brain.Value);
        var (effectiveInstructions, effectiveModel, effectiveScope) = await BuildEffectiveContextAsync(request, ct);
        var scopedTools = validatedContracts.Length == 0 && normalizedSources.Length > 0 ? await ResolveToolsAsync(normalizedSources, ct) : [];
        var (answer, actualModel, toolsCalled) = await ExecuteAskAsync(
            request, effectiveInstructions, effectiveModel, effectiveScope, validatedContracts, normalizedSources, scopedTools, maxSteps, ct);
        await Store(new AgentAskState(answer, actualModel, toolsCalled));
        return new AgentAskResult(answer, actualModel, toolsCalled);
    }

    internal static string[] NormalizeToolSources(string[]? toolSources, string brainId)
    {
        if (toolSources is not { Length: > 0 }) { return []; }
        var keys = new List<string>(toolSources.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in toolSources.Where(static r => !string.IsNullOrWhiteSpace(r)))
        {
            var trimmed = raw.Trim();
            var qualified = trimmed;
            if (trimmed.StartsWith("connection/", StringComparison.Ordinal) && trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries) is { Length: 3 } seg)
            {
                qualified = ConnectionKeys.For(brainId, seg[1], seg[2]);
            }

            if (seen.Add(qualified)) { keys.Add(qualified); }
        }

        return [.. keys];
    }

    private async Task<(string Answer, string? ModelId, string[]? ToolsCalled)> ExecuteAskAsync(
        AgentAskRequest request, string instructions, string? model, string? memoryScope,
        string[] contracts, string[] normalizedSources, IReadOnlyList<AIFunction> scopedTools, int maxSteps, CancellationToken ct)
    {
        var hasCatalog = services?.GetService<ModelCatalog>() is not null
            && (services.GetService<IChatClient>() is not null || inference is not null || services.GetService<IModelInference>() is not null || services.GetService<ICredentialResolver>() is not null);
        if (!hasCatalog || (contracts.Length == 0 && scopedTools.Count == 0))
        {
            var (directAnswer, directModel) = await AgentAskDirectHelper.AnswerDirectAsync(services, inference, Brain, Context, Id.Brain, instructions, request.Prompt, model, request.ResponseSchemaJson, ct);
            return (directAnswer, directModel, null);
        }

        var (loopAnswer, loopModel, called) = await RunScopedAgentLoopAsync(
            instructions, request.Prompt, model, contracts, contracts.Length > 0 ? normalizedSources : null, scopedTools, memoryScope, maxSteps, ct);
        if (!string.IsNullOrWhiteSpace(request.ResponseSchemaJson)) { loopAnswer = await CoerceJsonSchemaAsync(loopAnswer, request.ResponseSchemaJson!, instructions, model, ct); }
        return (loopAnswer, loopModel ?? model, called);
    }

    private async Task<string[]> ValidateRequestedContractsAsync(string[]? requested, CancellationToken ct)
    {
        if (requested is not { Length: > 0 }) { return []; }
        var surface = services?.GetService<NeuronSurface>();
        var edge = services?.GetService<CallerAuthority>();
        var stamp = Context.Caller;
        var agentCaller = edge is not null && stamp?.For is { } person ? edge.Agent(person, stamp.Brain, Id.FullKey()) : null;
        if (surface is null || agentCaller is null)
        {
            throw new UnauthorizedAccessException($"Contract '{requested[0].Trim()}' is not permitted for IAgentAsk skill delegation (the stamped caller may not call it).");
        }

        var callableSurface = await surface.ForCallerAsync(agentCaller, static c => !ContractCatalog.IsAuthorityOrInternal(c), ct);
        var callableNames = (await callableSurface.Contracts(ct)).ToHashSet(StringComparer.Ordinal);
        return await CollectPermittedContractsAsync(requested, surface, callableSurface, callableNames, ct);
    }

    private static async Task<string[]> CollectPermittedContractsAsync(
        string[] requested, NeuronSurface surface, NeuronSurface callableSurface, HashSet<string> callableNames, CancellationToken ct)
    {
        var list = new List<string>(requested.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in requested.Where(static r => !string.IsNullOrWhiteSpace(r)))
        {
            var contract = raw.Trim();
            var resolved = await surface.TryResolveContract(contract, ct);
            if (resolved is not { IsInterface: true } || ContractCatalog.IsAuthorityOrInternal(resolved) || !callableNames.Contains(callableSurface.CurrentName(resolved.FullName ?? contract)))
            {
                throw new UnauthorizedAccessException($"Contract '{contract}' is not permitted for IAgentAsk skill delegation (the stamped caller may not call it).");
            }

            if (seen.Add(contract)) { list.Add(contract); }
        }

        return [.. list];
    }

    private async Task<(string Instructions, string? Model, string? MemoryScope)> BuildEffectiveContextAsync(AgentAskRequest request, CancellationToken ct)
    {
        var instructions = request.Instructions?.Trim() ?? string.Empty;
        var model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();
        var memoryScope = string.IsNullOrWhiteSpace(request.MemoryScope) ? null : request.MemoryScope.Trim();
        if (!string.IsNullOrWhiteSpace(request.SpecialistHandle))
        {
            var handle = request.SpecialistHandle.Trim().TrimStart('@').ToLowerInvariant();
            memoryScope ??= $"memory/bots/{handle}";
            if (string.IsNullOrWhiteSpace(instructions)) { instructions = $"You are @{handle}, a focused specialist agent executing a bounded skill step."; }
        }

        if (!string.IsNullOrWhiteSpace(memoryScope))
        {
            if (!MemoryScope.TryParseKey(memoryScope, out _)) { throw new ArgumentException($"Invalid memory scope '{memoryScope}'.", nameof(request)); }
            instructions = await AppendScopedMemoryAsync(instructions, request.Prompt, memoryScope, ct);
        }

        return (instructions, model, memoryScope);
    }

    private async Task<string> AppendScopedMemoryAsync(string instructions, string prompt, string memoryScope, CancellationToken ct)
    {
        try
        {
            if (Context.ClassOf(IBrainMemory.NeuronType) is not null)
            {
                var scope = string.Equals(memoryScope, IMemory.DefaultKey, StringComparison.Ordinal) ? "owner" : memoryScope;
                var pack = await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey).AssembleTurnPack(prompt, activeScope: scope, limit: 6, ct: ct);
                return string.IsNullOrWhiteSpace(pack.FormattedInstructionsBlock) ? instructions
                    : string.IsNullOrWhiteSpace(instructions) ? pack.FormattedInstructionsBlock : instructions + "\n\n" + pack.FormattedInstructionsBlock;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogDebug(ex, "Memory recall skipped for ai.ask key {Key}.", Id.Key); }
        return instructions;
    }

    private async Task<IReadOnlyList<AIFunction>> ResolveToolsAsync(string[] normalizedSources, CancellationToken ct)
    {
        if (normalizedSources.Length == 0 || services?.GetService<NeuronSurface>() is not { } surface) { return []; }
        try { return await ToolSourceTools.ForKeys(surface, normalizedSources, services.GetService<CallerAuthority>(), Id.FullKey(), ct, _logger); }
        catch (Exception error) when (error is not OperationCanceledException) { WarnResolvingToolSources(_logger, error); return []; }
    }

    private async Task<(string Answer, string? ModelId, string[] ToolsCalled)> RunScopedAgentLoopAsync(
        string instructions, string question, string? model, string[] contracts, string[]? toolSources,
        IReadOnlyList<AIFunction> onlyTools, string? memoryScope, int maxSteps, CancellationToken ct)
    {
        var plan = new TurnPlan(
            Id.Brain.Value, Id.FullKey(), Id.Key, [], null, new IntoChat.Modules.AI.Inference.AiMessage("user", [new IntoChat.Modules.AI.Inference.AiText(question)]),
            instructions, [], string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model), null, maxSteps, Streaming: false)
        {
            AgentName = "ai.runtime",
            RequestedContracts = contracts.Length > 0 ? contracts : null,
            ToolSources = contracts.Length > 0 && toolSources is { Length: > 0 } ? toolSources : null,
            OnlyTools = contracts.Length == 0 && onlyTools.Count > 0 ? onlyTools : null,
            MemoryScopeKey = memoryScope,
        };
        var loop = new AgentTurnLoop(services!, logger: loggerFactory?.CreateLogger<AgentTurnLoop>(), loggerFactory: loggerFactory);
        var sink = new BufferedTurnSink(model);
        var edge = services!.GetService<CallerAuthority>();
        using (edge is not null && Context.Caller is not null ? edge.Enter(Context.Caller) : null)
        {
            await loop.ExecuteAsync(plan, sink, ct);
        }

        if (sink.Failure is not null) { throw new InvalidOperationException(sink.Failure.Message); }
        return (sink.Answer, sink.SelectedModel, sink.ToolsCalled);
    }

    private async Task<string> CoerceJsonSchemaAsync(string candidate, string schemaJson, string instructions, string? model, CancellationToken ct)
    {
        try { return ModelReply.Object(candidate).GetRawText(); }
        catch (InvalidDataException) { return (await AgentAskDirectHelper.AnswerDirectAsync(services, inference, Brain, Context, Id.Brain, instructions, $"Convert the following agent findings into one JSON object matching the required schema:\n\n{candidate}", model, schemaJson, ct)).Answer; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "resolving tool sources for ai.ask; falling back to plain model answer")]
    private static partial void WarnResolvingToolSources(ILogger logger, Exception exception);
}
