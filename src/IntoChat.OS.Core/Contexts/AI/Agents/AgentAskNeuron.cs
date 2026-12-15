using System.Reflection;
using System.Text;
using DigitalBrain.Access;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;

namespace IntoChat.OS.Modules.AI.Agents;

[GenerateSerializer, Alias("ai.ask-state")]
internal sealed partial record AgentAskState(
    [property: Id(0)] string? Answer,
    [property: Id(1)] string? ModelId = null,
    [property: Id(2)] string[]? ToolsCalled = null)
{
    public AgentAskState() : this((string?)null) { }
}

// The key is the caller's idempotency key: the answer is stored before it is returned, so a repeated ask (after a crash or a
// retry) returns the same text/structured outcome and the model is called once.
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
        if (State.Answer is { } kept)
        {
            return kept;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        var result = await AskAgent(new AgentAskRequest(
            Prompt: question,
            Instructions: instructions,
            ToolSources: toolSources,
            Model: model,
            MaxSteps: DefaultMaxToolModelCalls)).ConfigureAwait(true);
        return result.Answer;
    }

    public async Task<AgentAskResult> AskAgent(AgentAskRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (State.Answer is { } kept)
        {
            return new AgentAskResult(kept, State.ModelId, State.ToolsCalled);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);
        var maxSteps = Math.Clamp(request.MaxSteps <= 0 ? DefaultMaxToolModelCalls : request.MaxSteps, 1, 32);
        var validatedContracts = await ValidateRequestedContractsAsync(request.Contracts, ct).ConfigureAwait(true);
        var normalizedToolSources = NormalizeToolSources(request.ToolSources, Id.Brain.Value);

        var (effectiveInstructions, effectiveModel, effectiveMemoryScope) = await BuildEffectiveContextAsync(request, ct).ConfigureAwait(true);

        string answer;
        string? actualModel = effectiveModel;
        string[]? toolsCalled = null;

        var hasCatalog = services?.GetService<ModelCatalog>() is not null
            && (services.GetService<IChatClient>() is not null
                || inference is not null
                || services.GetService<IModelInference>() is not null
                || services.GetService<IAiCredentials>() is not null);

        var scopedTools = validatedContracts.Length == 0 && normalizedToolSources.Length > 0
            ? await ResolveToolsAsync(normalizedToolSources, ct).ConfigureAwait(true)
            : [];

        var shouldRunAgentLoop = hasCatalog && (validatedContracts.Length > 0 || scopedTools.Count > 0);
        if (shouldRunAgentLoop)
        {
            var (loopAnswer, loopModel, called) = await RunScopedAgentLoopAsync(
                effectiveInstructions,
                request.Prompt,
                effectiveModel,
                validatedContracts,
                validatedContracts.Length > 0 ? normalizedToolSources : null,
                scopedTools,
                effectiveMemoryScope,
                maxSteps,
                ct).ConfigureAwait(true);
            answer = loopAnswer;
            actualModel = loopModel ?? actualModel;
            toolsCalled = called;

            if (!string.IsNullOrWhiteSpace(request.ResponseSchemaJson))
            {
                answer = await CoerceJsonSchemaAsync(answer, request.ResponseSchemaJson!, effectiveInstructions, effectiveModel, ct).ConfigureAwait(true);
            }
        }
        else
        {
            (answer, actualModel) = await AnswerDirectAsync(
                effectiveInstructions,
                request.Prompt,
                effectiveModel,
                request.ResponseSchemaJson,
                ct).ConfigureAwait(true);
        }

        await Store(new AgentAskState(answer, actualModel, toolsCalled)).ConfigureAwait(true);
        return new AgentAskResult(answer, actualModel, toolsCalled);
    }

    private async Task<string[]> ValidateRequestedContractsAsync(string[]? requested, CancellationToken ct)
    {
        if (requested is not { Length: > 0 })
        {
            return [];
        }

        var surface = services?.GetService<NeuronSurface>();
        var edge = services?.GetService<EdgeAuthority>();
        var stamp = Context.Caller;
        var agentCaller = edge is not null && stamp?.For is { } person ? edge.Agent(person, stamp.Brain, Id.FullKey()) : null;

        var list = new List<string>(requested.Length);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in requested)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var contract = raw.Trim();
            if (!await IsCallableContractAsync(surface, agentCaller, contract, ct).ConfigureAwait(true))
            {
                throw new UnauthorizedAccessException(
                    $"Contract '{contract}' is not permitted for IAgentAsk skill delegation (the stamped caller may not call it).");
            }

            if (seen.Add(contract))
            {
                list.Add(contract);
            }
        }

        return [.. list];
    }

    // A requested contract is permitted only when the agent caller of this brain could call one of its operations through the
    // kernel access oracle: secrets, identity, internal and person-only contracts fail closed here and are also denied at call time.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Neuron contract interfaces and methods are preserved at compile time by AotPreservationGenerator.")]
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Neuron contract aliases are preserved at compile time by AotPreservationGenerator.")]
    private async Task<bool> IsCallableContractAsync(NeuronSurface? surface, Caller? caller, string contractName, CancellationToken ct)
    {
        if (surface is null || caller is null || await surface.TryResolveContract(contractName, ct).ConfigureAwait(true) is not { IsInterface: true } contract
            || IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsAuthorityOrInternal(contract))
        {
            return false;
        }

        var alias = contract.GetCustomAttribute<NeuronAliasAttribute>(inherit: false)?.Alias
            ?? contract.GetCustomAttribute<DefaultNeuronTypeAttribute>(inherit: false)?.Type;
        var type = string.IsNullOrWhiteSpace(alias) || alias.Contains('/', StringComparison.Ordinal) ? contract.Name : alias;
        var target = new DigitalBrain.NeuronId(caller.Brain, type, "ai.ask");
        return contract.GetMethods(BindingFlags.Instance | BindingFlags.Public)
            .Any(method => !method.IsSpecialName && AccessQuery.CanCall(caller, target, contract, method));
    }

    private async Task<(string Instructions, string? Model, string? MemoryScope)> BuildEffectiveContextAsync(
        AgentAskRequest request,
        CancellationToken ct)
    {
        var instructions = request.Instructions?.Trim() ?? string.Empty;
        var model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim();
        var memoryScope = string.IsNullOrWhiteSpace(request.MemoryScope) ? null : request.MemoryScope.Trim();

        if (!string.IsNullOrWhiteSpace(request.SpecialistHandle))
        {
            var handle = request.SpecialistHandle.Trim().TrimStart('@').ToLowerInvariant();
            memoryScope ??= $"memory/bots/{handle}";
            if (string.IsNullOrWhiteSpace(instructions))
            {
                instructions = $"You are @{handle}, a focused specialist agent executing a bounded skill step.";
            }
        }

        if (!string.IsNullOrWhiteSpace(memoryScope))
        {
            if (!IntoChat.OS.Modules.AI.Memory.MemoryScope.TryParseKey(memoryScope, out _))
            {
                throw new ArgumentException($"Invalid memory scope '{memoryScope}'.", nameof(request));
            }

            try
            {
                if (Context.ClassOf(IBrainMemory.NeuronType) is not null && string.Equals(memoryScope, IMemory.DefaultKey, StringComparison.Ordinal))
                {
                    var pack = await Brain.Get<IBrainMemory>(IBrainMemory.DefaultKey)
                        .AssembleTurnPack(request.Prompt, activeScope: "owner", limit: 6, ct: ct)
                        .ConfigureAwait(true);
                    if (!string.IsNullOrWhiteSpace(pack.FormattedInstructionsBlock))
                    {
                        instructions = string.IsNullOrWhiteSpace(instructions)
                            ? pack.FormattedInstructionsBlock
                            : instructions + "\n\n" + pack.FormattedInstructionsBlock;
                    }
                }
                else if (Context.ClassOf("ai.memory") is not null)
                {
                    var hits = await Brain.Get<IMemory>(memoryScope).Search(request.Prompt, limit: 6).ConfigureAwait(true);
                    if (hits.Length > 0)
                    {
                        var sb = new StringBuilder(instructions);
                        if (sb.Length > 0) { sb.AppendLine().AppendLine(); }
                        sb.AppendLine("Recalled memory:");
                        foreach (var hit in hits)
                        {
                            sb.Append("- ").AppendLine(hit.Snippet);
                        }
                        instructions = sb.ToString().Trim();
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Memory recall skipped for ai.ask key {Key}.", Id.Key);
            }
        }

        return (instructions, model, memoryScope);
    }

    private async Task<IReadOnlyList<AIFunction>> ResolveToolsAsync(string[] normalizedSources, CancellationToken ct)
    {
        if (normalizedSources.Length == 0 || services is null)
        {
            return [];
        }

        var surface = services.GetService<NeuronSurface>();
        if (surface is null)
        {
            return [];
        }

        try
        {
            var edge = services.GetService<EdgeAuthority>();
            return await ToolSourceTools.ForKeys(surface, normalizedSources, edge, Id.FullKey(), ct, _logger).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_resolving_tool_sources_for_ai_ask_fa(_logger, error);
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

    private async Task<(string Answer, string? ModelId, string[] ToolsCalled)> RunScopedAgentLoopAsync(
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
            ScopeId: Id.Brain.Value,
            Conversation: Id.FullKey(),
            RunId: Id.Key,
            Transcript: [],
            Summary: null,
            Input: new AiMessage("user", [new AiText(question)]),
            Instructions: instructions,
            Contexts: [],
            Model: string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model),
            Options: null,
            MaxModelCalls: maxSteps,
            Streaming: false)
        {
            AgentName = "ai.ask",
            RequestedContracts = contracts.Length > 0 ? contracts : null,
            ToolSources = contracts.Length > 0 && toolSources is { Length: > 0 } ? toolSources : null,
            OnlyTools = contracts.Length == 0 && onlyTools.Count > 0 ? onlyTools : null,
            MemoryScopeKey = memoryScope,
        };

        var edge = services?.GetService<EdgeAuthority>();
        var caller = Context.Caller;
        var text = new StringBuilder();
        var calledTools = new List<string>();
        string? selectedModel = model;
        AgentTurnEvent.TurnFailed? failure = null;

        var loop = new AgentTurnLoop(
            services!,
            logger: loggerFactory?.CreateLogger<AgentTurnLoop>(),
            loggerFactory: loggerFactory);

        await using var enumerator = loop.Run(plan, ct).GetAsyncEnumerator(ct);
        while (true)
        {
            bool moved;
            using (edge is not null && caller is not null ? edge.Enter(caller) : null)
            {
                moved = await enumerator.MoveNextAsync().ConfigureAwait(true);
            }
            if (!moved)
            {
                break;
            }

            switch (enumerator.Current)
            {
                case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                    selectedModel = selected.Model.Model;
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

    private async Task<(string Answer, string? ModelId)> AnswerDirectAsync(
        string instructions,
        string prompt,
        string? model,
        string? responseSchemaJson,
        CancellationToken ct)
    {
        var effectivePrompt = string.IsNullOrWhiteSpace(responseSchemaJson)
            ? prompt
            : $"{prompt}\n\nReply with one valid JSON object matching this JSON schema:\n{responseSchemaJson}";

        var testInference = inference ?? services?.GetService<IModelInference>();
        if (testInference is not null && services?.GetService<ModelCatalog>() is null)
        {
            var chosen = string.IsNullOrWhiteSpace(model) ? (ModelId?)null : new ModelId(model);
            var reply = await ModelReply.Answer(
                (req, token) => testInference.Generate(
                    string.IsNullOrWhiteSpace(responseSchemaJson)
                        ? req
                        : req with { Options = (req.Options ?? new InferenceOptions()) with { ResponseSchemaJson = responseSchemaJson } },
                    chosen,
                    token,
                    Id.Brain.Value),
                instructions,
                effectivePrompt,
                ct).ConfigureAwait(true);

            if (!string.IsNullOrWhiteSpace(responseSchemaJson))
            {
                reply = ModelReply.Object(reply).GetRawText();
            }

            return (reply, model);
        }

        if (services?.GetService<ModelCatalog>() is not null)
        {
            var selection = string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model);
            using var lease = await ModelCatalog.ResolveRoleClientAsync(
                services,
                Id.Brain,
                ModelRole.Chat,
                explicitSelection: selection,
                ct: ct).ConfigureAwait(true);
            var settings = !string.IsNullOrWhiteSpace(responseSchemaJson) && lease.Descriptor.StructuredOutput == CapabilitySupport.Supported
                ? new InferenceOptions(ResponseSchemaJson: responseSchemaJson)
                : null;
            var options = InferenceMapping.CreateOptions(lease.Model, settings, lease.Descriptor);

            var chatMessages = new List<ChatMessage>(2);
            if (!string.IsNullOrWhiteSpace(instructions))
            {
                chatMessages.Add(new(ChatRole.System, instructions));
            }
            chatMessages.Add(new(ChatRole.User, effectivePrompt));

            var response = await lease.Client.GetResponseAsync(chatMessages, options, ct).ConfigureAwait(true);
            var answer = (response.Text ?? string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(responseSchemaJson))
            {
                answer = ModelReply.Object(answer).GetRawText();
            }

            return (answer, response.ModelId ?? lease.Model.Model);
        }

        if (Context.ClassOf("ai.llm") is not null)
        {
            var llm = Brain.Get<ILLM>();
            var selection = string.IsNullOrWhiteSpace(model) ? null : new ModelSelection(model);
            if (!string.IsNullOrWhiteSpace(responseSchemaJson))
            {
                var json = await llm.ClassifyJson(prompt, responseSchemaJson, instructions, selection, ct).ConfigureAwait(true);
                return (ModelReply.Object(json).GetRawText(), model);
            }

            var answer = await llm.Ask(prompt, instructions, selection, ct).ConfigureAwait(true);
            return (answer, model);
        }

        throw new NoProviderConfiguredException("No configured AI model provider is available for IAgentAsk.");
    }

    private async Task<string> CoerceJsonSchemaAsync(
        string candidate,
        string schemaJson,
        string instructions,
        string? model,
        CancellationToken ct)
    {
        try
        {
            return ModelReply.Object(candidate).GetRawText();
        }
        catch (InvalidDataException)
        {
            var (repaired, _) = await AnswerDirectAsync(
                instructions,
                $"Convert the following agent findings into one JSON object matching the required schema:\n\n{candidate}",
                model,
                schemaJson,
                ct).ConfigureAwait(true);
            return repaired;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "resolving tool sources for ai.ask; falling back to plain model answer")]
    private static partial void Warn_resolving_tool_sources_for_ai_ask_fa(ILogger logger, Exception exception);
}
