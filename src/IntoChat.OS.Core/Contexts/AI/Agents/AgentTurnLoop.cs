using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Web;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Agents;

// Single canonical MEAI ChatClientBuilder + ChatClientAgent turn runtime:
// SystemOneFastPathChatClient -> UseLogging -> UseFunctionInvocation -> CallIdNormalizerChatClient -> DeviceFailoverChatClient -> inner IChatClient.
internal sealed partial class AgentTurnLoop(
    IServiceProvider services,
    Func<string, CancellationToken, Task<ContextSnapshot>>? readContext = null,
    Func<string, CancellationToken, Task<IReadOnlyList<string>>>? readOpenApps = null,
    ILogger<AgentTurnLoop>? logger = null,
    ILoggerFactory? loggerFactory = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentTurnLoop>.Instance;

    public async IAsyncEnumerable<AgentTurnEvent> Run(TurnPlan plan, [EnumeratorCancellation] CancellationToken ct)
    {
        var telemetryConversation = plan.Conversation.StartsWith(plan.ScopeId + "/conversations/", StringComparison.Ordinal)
            ? plan.Conversation[(plan.ScopeId.Length + 1)..]
            : plan.Conversation;
        using var turn = AgentTelemetry.Turn(plan.AgentName ?? AgentName(plan.Conversation), telemetryConversation, plan.RunId);
        await using var steps = Steps(plan, turn, ct).GetAsyncEnumerator(ct);
        AgentTurnEvent.TurnFailed? failure = null;
        while (true)
        {
            if (turn is not null) { Activity.Current = turn; }
            try { if (!await steps.MoveNextAsync()) { break; } }
            catch (Exception error)
            {
                LogTurnStepFailed(_logger, error);
                var cancelled = error is OperationCanceledException && ct.IsCancellationRequested;
                failure = new(cancelled ? "The run was interrupted." : error.Message, cancelled)
                {
                    Failure = cancelled ? AgentFailure.Unknown : AgentFailures.Classify(error),
                };
                break;
            }
            yield return steps.Current;
        }
        if (failure is not null) { turn?.SetStatus(ActivityStatusCode.Error, failure.Message); yield return failure; }
    }

    internal static IReadOnlyList<AIFunction> Boosted(IReadOnlyList<AIFunction> routed, IReadOnlyList<AIFunction> pool, SystemOneHint? fastPath)
        => AgentToolSet.Boosted(routed, pool, fastPath);

    internal static string AgentName(string conversation)
    {
        var parts = conversation.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : conversation;
    }

    internal static bool IsTrustedInterrupt(ContextEntry entry)
        => entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    internal static string Absolute(string brain, string key)
        => key.StartsWith("context/", StringComparison.Ordinal) ? ContextKeys.Of(brain, key["context/".Length..]) : key;

    private static Func<Type, bool>? RoomFilter(TurnPlan plan)
        => plan.TrustPosture == ThreadTrustPosture.CrossBrainShared ? SharedRoomAgentPolicy.IsRoomSafeContract : null;

    private bool SensitiveTelemetry => services.GetService<IOptions<AIOptions>>()?.Value.Telemetry.EnableSensitiveData ?? false;

    private async IAsyncEnumerable<AgentTurnEvent> Steps(TurnPlan plan, Activity? turn, [EnumeratorCancellation] CancellationToken ct)
    {
        if (plan.MaxModelCalls is < 1 or > 512) { throw new ArgumentOutOfRangeException(nameof(plan), "MaxModelCalls must be between 1 and 512."); }
        if (plan.OnlyTools is not null && (plan.RequestedContracts is { Length: > 0 } || plan.ToolSources is not null || plan.IncludeComponentOperations))
        {
            throw new ArgumentException("A plan restricted to OnlyTools cannot also compose contracts, tool sources or component operations.", nameof(plan));
        }

        yield return new AgentTurnEvent.Started(plan.RunId);
        var contexts = await ReadContexts(plan.Contexts, DigitalBrain.Brains.BrainKey.BrainOf(plan.Conversation), ct);
        if (contexts.FirstOrDefault(IsTrustedInterrupt) is { } interrupt)
        {
            yield return new AgentTurnEvent.TurnFailed("Blocked: " + interrupt.Text, false);
            yield break;
        }

        var overrides = contexts.Where(e => e.EffectiveTags.Contains(ContextTags.Inference)).Select(e => InferenceOverride.Parse(e.Text)).ToArray();
        var surface = services.GetService<NeuronSurface>();
        var edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
        List<ContractTool> contractTools = [];
        List<AIFunction> routableTools = [], allTools = [], deferredAppOperationTools = [];
        List<AITool> activeTools = [];
        NeuronSurface? restricted = null;
        IReadOnlyList<AIFunction> meta = [];
        Type[] contractTypes = [];

        if (plan.OnlyTools is null && surface is { CanObserve: true } && AgentTools.AgentCaller(edge, plan.Conversation) is { } agentCaller)
        {
            var roomFiltered = await surface.ForCallerAsync(agentCaller, RoomFilter(plan), ct).ConfigureAwait(false);
            IReadOnlyList<string> callable = [.. (await roomFiltered.Contracts(ct).ConfigureAwait(false))
                .Where(name => !NeuronContractDiscovery.IsAuthorityOrInternal(roomFiltered.FindContract(name)))];
            if (plan.RequestedContracts is { Length: > 0 } requested)
            {
                var wanted = requested.Select(surface.CurrentName).ToHashSet(StringComparer.Ordinal);
                callable = [.. callable.Where(wanted.Contains)];
            }
            if (callable.Count > 0)
            {
                restricted = roomFiltered.Restrict([.. callable]);
                meta = AgentTools.Meta(edge, restricted, plan.Conversation);
                contractTypes = [.. callable.Select(surface.FindContract).Distinct()];
                contractTools.AddRange(AgentTools.For(edge, restricted, contractTypes, plan.Conversation, plan.MemoryScopeKey));
                routableTools.AddRange(contractTools);
                if (plan.ToolSources is null)
                {
                    routableTools.AddRange(await ToolSourceTools.For(restricted, contractTypes, edge, plan.Conversation, ct, _logger));
                }
                allTools.AddRange(meta);
                allTools.AddRange(routableTools);
            }
        }

        if (plan.ToolSources is { Length: > 0 } scopedKeys && surface is not null)
        {
            var scopedTools = await ToolSourceTools.ForKeys(surface, scopedKeys, edge, plan.Conversation, ct, _logger);
            routableTools.AddRange(scopedTools);
            allTools.AddRange(scopedTools);
        }
        if (plan.OnlyTools is { } onlyTools) { routableTools.AddRange(onlyTools); allTools.AddRange(onlyTools); }

        DigitalBrain.Neurons.INeuronProxies? operationProxies = null;
        IReadOnlyList<string> openApps = [];
        if (plan.IncludeComponentOperations && services.GetService<DigitalBrain.Neurons.INeuronProxies>() is { } proxies)
        {
            operationProxies = proxies;
            openApps = await ReadOpenApps(proxies, DigitalBrain.Brains.BrainKey.BrainOf(plan.Conversation), ct);
            var allowedApps = ToolPolicy.AppsForAssistant(plan.AlwaysOnOperationApps, openApps, plan.OpenedOperationApps);
            var operationTools = AgentTools.Operations(edge, proxies, plan.Conversation, allowedApps, _logger);
            routableTools.AddRange(operationTools);
            allTools.AddRange(operationTools);
            var openNames = operationTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
            deferredAppOperationTools.AddRange(AgentTools.AllInstalledOperations(edge, proxies, plan.Conversation, _logger).Where(op => openNames.Add(op.Name)));
        }

        var catalog = services.GetRequiredService<ModelCatalog>();
        var (selection, settings) = InferenceMapping.Merge(plan.Model, plan.Options, overrides);
        if (!string.IsNullOrWhiteSpace(plan.Model?.Model) && selection is not null) { selection = selection with { Model = plan.Model.Model }; }
        var hasAnyTools = allTools.Count > 0 || deferredAppOperationTools.Count > 0;
        var resolved = await catalog.Resolve(plan.ScopeId, selection, hasAnyTools, ct);
        IChatClient? client = null;
        if (resolved.Provider == AiProvider.Device)
        {
            var (deviceClient, unavailableReason) = await catalog.TryCreateDeviceRouteClientAsync(plan.ScopeId, resolved, ct);
            if (deviceClient is not null) { client = deviceClient; }
            else { resolved = await catalog.ResolveCloudFallbackAsync(plan.ScopeId, ModelRole.Chat, selection, hasAnyTools, resolved.Model, unavailableReason ?? "offline", ct); }
        }

        var isLocalModel = resolved.Provider is AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.Device;
        if (restricted is not null || routableTools.Count > 0 || deferredAppOperationTools.Count > 0)
        {
            var useNativeWebSearch = restricted is not null && resolved.Provider == AiProvider.Anthropic
                && Array.Exists(contractTypes, static c => c == typeof(IWebSearch))
                && await IsNativeWebSearchEnabledAsync(restricted, edge, plan.Conversation, ct);
            if (useNativeWebSearch)
            {
                contractTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                routableTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                allTools.RemoveAll(AgentToolSet.IsWebSearchTool);
            }
            if (restricted is not null && Array.Exists(contractTypes, static c => c == typeof(IntoChat.OS.Modules.Flutter.Screens.IDynamicScreen)))
            {
                var existing = routableTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var screenTool in AgentToolSet.CreateCoreScreenTools(restricted, edge, plan.Conversation).Where(t => existing.Add(t.Name)))
                {
                    routableTools.Add(screenTool);
                    allTools.Add(screenTool);
                }
            }

            var inputText = string.Join(" ", plan.Input.Content.OfType<AiText>().Select(static part => part.Text));
            var routed = AgentToolSet.SelectInitial(routableTools, inputText, plan.FastPath, meta.Count > 0, plan.PreferredToolNames, isLocalModel ? AgentToolSet.LocalModelMaxActiveTools : null);
            if (deferredAppOperationTools.Count > 0) { routableTools.AddRange(deferredAppOperationTools); allTools.AddRange(deferredAppOperationTools); }
            activeTools.AddRange(meta);
            foreach (var fn in routed) { activeTools.Add(ToolApproval.WithApprovalIfNeeded(fn, (fn as ContractTool)?.Schema.ReadOnly ?? false, plan.RequireApprovalForWrites)); }
            if (deferredAppOperationTools.Count > 0 && plan.PreferredToolNames is { Length: > 0 } resonantNames)
            {
                var activeSet = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var hit in resonantNames.Take(6).Select(n => deferredAppOperationTools.FirstOrDefault(t => string.Equals(t.Name, n, StringComparison.Ordinal))).OfType<AIFunction>().Where(t => activeSet.Add(t.Name)))
                {
                    activeTools.Add(ToolApproval.WithApprovalIfNeeded(hit, readOnly: false, plan.RequireApprovalForWrites));
                }
            }
            if (useNativeWebSearch) { activeTools.Add(new HostedWebSearchTool()); }
        }

        var (options, selectedDescriptor, effectivePlan) = BuildTurnOptions(catalog, plan, selection, settings, resolved, activeTools, openApps);
        if (routableTools.Count > activeTools.OfType<AIFunction>().Count() && (meta.Count > 0 || deferredAppOperationTools.Count > 0))
        {
            var searchFn = AgentToolSet.CreateToolsSearchFunction(routableTools, activeTools, options);
            allTools.Add(searchFn);
            activeTools.Add(searchFn);
            if (isLocalModel) { AgentToolSet.CapForLocalModel(activeTools, effectivePlan.FastPath); }
            options.Tools = [.. activeTools];
            options.ToolMode = ChatToolMode.Auto;
        }
        else if (isLocalModel && activeTools.Count > AgentToolSet.LocalModelMaxActiveTools)
        {
            AgentToolSet.CapForLocalModel(activeTools, effectivePlan.FastPath);
            options.Tools = [.. activeTools];
        }

        yield return new AgentTurnEvent.ModelSelected(resolved, selectedDescriptor);
        client ??= await catalog.CreateClient(effectivePlan.ScopeId, resolved, ct);

        var historyMessages = new List<ChatMessage>(effectivePlan.Transcript.Length + 1);
        if (!string.IsNullOrWhiteSpace(effectivePlan.Summary)) { historyMessages.Add(new(ChatRole.System, "Earlier conversation summary:\n" + effectivePlan.Summary.Trim())); }
        historyMessages.AddRange(effectivePlan.Transcript.Select(InferenceMapping.ToChatMessage));

        var knowledgeMessages = contexts.Where(e => e.EffectiveTags.Length == 0 && e.Text.Length > 0).Select(e => new ChatMessage(ChatRole.System, e.Text)).ToList();
        if (effectivePlan.FastPath is { } hint && activeTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, hint.Tool, StringComparison.Ordinal)))
        {
            knowledgeMessages.Add(new(ChatRole.System, hint.Instruction));
            turn?.SetTag("intochat.system_one.tool", hint.Tool);
            turn?.SetTag("intochat.system_one.confidence", hint.Confidence);
        }

        var inputMessage = InferenceMapping.ToChatMessage(effectivePlan.Input);
        var additionalTools = new List<AITool>(allTools);
        if (restricted is not null && Array.Exists(contractTypes, static c => c == typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio))
            && Array.Exists(contractTypes, static c => string.Equals(c.FullName, "IntoChat.OS.Modules.Mcp.IMcpToolConnection", StringComparison.Ordinal)))
        {
            var activateStudioFn = AgentToolSet.CreateActivateArtCraftStudioFunction(restricted, edge, plan.Conversation, routableTools, allTools, activeTools, additionalTools, options, _logger);
            allTools.Add(activateStudioFn); activeTools.Add(activateStudioFn); additionalTools.Add(activateStudioFn);
            options.Tools = [.. activeTools];
        }

        var compactionBudget = TurnCompactionFactory.CalculateBudget(resolved, selectedDescriptor,
            string.IsNullOrWhiteSpace(effectivePlan.ResonantPlaybookInstructions) ? options.Instructions : options.Instructions + "\n\n" + effectivePlan.ResonantPlaybookInstructions,
            activeTools, knowledgeMessages);

        ResolvedRoleClient? summarizerLease = null;
        var needsSummarizer = historyMessages.Count >= compactionBudget.SummarizeMessageThreshold
            || (historyMessages.Sum(static m => m.Text?.Length ?? 0) / 3) >= compactionBudget.SummarizeThresholdTokens;
        if (needsSummarizer)
        {
            try
            {
                var scopeBrain = DigitalBrain.Brains.BrainScope.IsValidId(effectivePlan.ScopeId) ? new DigitalBrain.BrainId(effectivePlan.ScopeId) : (DigitalBrain.BrainId?)null;
                summarizerLease = await catalog.ResolveRoleClientAsync(scopeBrain, ModelRole.Fast, requiresTools: false, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Fast summarizer role client unavailable; falling back to active turn client for compaction.");
            }
        }

        try
        {
            await foreach (var ev in ExecutePipelineAsync(client, catalog, effectivePlan, selection, settings, resolved, selectedDescriptor, compactionBudget,
                options, historyMessages, knowledgeMessages, inputMessage, routableTools, allTools, activeTools, additionalTools, openApps, edge,
                operationProxies, turn, summarizerLease?.Client ?? (needsSummarizer ? client : null), ct))
            {
                yield return ev;
            }
        }
        finally { summarizerLease?.Dispose(); }
    }

    private async IAsyncEnumerable<AgentTurnEvent> ExecutePipelineAsync(
        IChatClient primaryClient, ModelCatalog catalog, TurnPlan effectivePlan, ModelSelection? selection, InferenceOptions? settings,
        ResolvedModel activeResolved, ModelDescriptor activeDescriptor, TurnCompactionBudget activeBudget, ChatOptions initialOptions,
        IReadOnlyList<ChatMessage> historyMessages, IReadOnlyList<ChatMessage> knowledgeMessages, ChatMessage inputMessage,
        List<AIFunction> routableTools, List<AIFunction> allTools, List<AITool> activeTools, List<AITool> additionalTools,
        IReadOnlyList<string> openApps, DigitalBrain.Access.EdgeAuthority? edge, DigitalBrain.Neurons.INeuronProxies? operationProxies,
        Activity? turn, IChatClient? summarizerClient, [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = Channel.CreateUnbounded<(AgentTurnEvent Event, TaskCompletionSource? Ack)>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
        async Task EmitAckAsync(AgentTurnEvent ev, CancellationToken token)
        {
            var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await channel.Writer.WriteAsync((ev, ack), token).ConfigureAwait(false);
            await ack.Task.WaitAsync(token).ConfigureAwait(false);
        }
        void TryEmit(AgentTurnEvent ev) => channel.Writer.TryWrite((ev, null));

        var failoverClient = new DeviceFailoverChatClient(primaryClient, async (reason, currentOptions, fallbackCt) =>
        {
            if (activeResolved.Provider != AiProvider.Device) { throw new IntoChat.OS.Modules.Devices.DeviceUnavailableException(reason); }
            activeResolved = await catalog.ResolveCloudFallbackAsync(effectivePlan.ScopeId, ModelRole.Chat, selection, allTools.Count > 0, activeResolved.Model, reason, fallbackCt).ConfigureAwait(false);
            var (rebuilt, descriptor, _) = BuildTurnOptions(catalog, effectivePlan, selection, settings, activeResolved, activeTools, openApps);
            activeDescriptor = descriptor;
            activeBudget = TurnCompactionFactory.CalculateBudget(activeResolved, activeDescriptor, rebuilt.Instructions, activeTools, knowledgeMessages);
            CopyChatOptions(rebuilt, currentOptions);
            await EmitAckAsync(new AgentTurnEvent.ModelSelected(activeResolved, descriptor), fallbackCt).ConfigureAwait(false);
            return (await catalog.CreateClient(effectivePlan.ScopeId, activeResolved, fallbackCt).ConfigureAwait(false), currentOptions ?? rebuilt);
        });

        var resonanceProvider = ResonanceTurnPipeline.CurrentProvider ?? new ResonanceContextProvider(effectivePlan.ResonantPlaybookInstructions);
        resonanceProvider.AttachToolSurface(routableTools, activeTools, additionalTools, effectivePlan.RequireApprovalForWrites);

        var builder = new ChatClientBuilder(failoverClient)
            .Use(inner => new CallIdNormalizerChatClient(inner, new HashSet<string>(StringComparer.Ordinal), additionalTools))
            .UseFunctionInvocation(loggerFactory, cfg =>
            {
                cfg.MaximumIterationsPerRequest = effectivePlan.MaxModelCalls;
                cfg.MaximumConsecutiveErrorsPerRequest = 0;
                cfg.AllowConcurrentInvocation = false;
                cfg.AdditionalTools = additionalTools;
                cfg.FunctionInvoker = (ctx, invCt) => InvokeToolAsync(ctx, effectivePlan, activeResolved, activeDescriptor, initialOptions, knowledgeMessages,
                    routableTools, allTools, activeTools, additionalTools, edge, operationProxies, () => activeBudget, b => activeBudget = b, EmitAckAsync, TryEmit, invCt);
            });
        if (loggerFactory is not null) { builder.UseLogging(loggerFactory); }
        using var pipelineClient = builder
            .Use(inner => new SystemOneFastPathChatClient(inner, resonanceProvider, resonanceProvider.TurnContext?.ScopedServices,
                resonanceProvider.TurnContext?.Edge ?? edge, resonanceProvider.TurnContext?.CapturedCaller ?? edge?.Current,
                effectivePlan.Conversation, effectivePlan.RunId, resonanceProvider.TurnContext?.Seated,
                onEventAsync: (ev, evCt) =>
                {
                    if (ev is AgentTurnEvent.TextChunk) { TryEmit(ev); return Task.CompletedTask; }
                    return EmitAckAsync(ev, evCt);
                }))
            .Build();

        var orderedHistory = new List<ChatMessage>(knowledgeMessages.Count + historyMessages.Count);
        orderedHistory.AddRange(knowledgeMessages);
        orderedHistory.AddRange(historyMessages);
        var agentBaseOptions = initialOptions.Clone();
        agentBaseOptions.Tools = null;

        var agent = new ChatClientAgent(pipelineClient, new ChatClientAgentOptions
        {
            Name = effectivePlan.AgentName ?? AgentName(effectivePlan.Conversation),
            ChatOptions = agentBaseOptions,
            UseProvidedChatClientAsIs = true,
            ChatHistoryProvider = new SliceChatHistoryProvider(orderedHistory),
            AIContextProviders =
            [
                resonanceProvider,
                new TieredToolContextProvider(activeTools, runtimeInstructions: null, contextMessages: null),
                TurnCompactionFactory.CreateProvider(activeBudget, summarizerClient, effectivePlan.OnCompactionSummary, loggerFactory),
            ],
        }, loggerFactory);

        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runCt = runCts.Token;
        async Task RunAgentAsync()
        {
            if (turn is not null) { Activity.Current = turn; }
            var modelStart = Stopwatch.GetTimestamp();
            var firstTokenRecorded = false;
            void EmitText(string? text, string? modelId)
            {
                if (string.IsNullOrEmpty(text) || modelId?.StartsWith("gi-system1:", StringComparison.Ordinal) == true) { return; }
                if (!firstTokenRecorded) { firstTokenRecorded = true; AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(modelStart)); }
                TryEmit(new AgentTurnEvent.TextChunk(text));
            }
            try
            {
                var session = await agent.CreateSessionAsync(runCt).ConfigureAwait(false);
                ChatResponse finalResponse;
                if (effectivePlan.Streaming)
                {
                    var updates = new List<AgentResponseUpdate>();
                    await foreach (var update in agent.RunStreamingAsync([inputMessage], session, options: null, runCt).ConfigureAwait(false))
                    {
                        updates.Add(update);
                        EmitText(update.Text, update.AsChatResponseUpdate().ModelId);
                    }
                    finalResponse = updates.Select(static u => u.AsChatResponseUpdate()).ToChatResponse();
                }
                else
                {
                    var agentResponse = await agent.RunAsync([inputMessage], session, options: null, runCt).ConfigureAwait(false);
                    finalResponse = new ChatResponse([.. agentResponse.Messages]) { Usage = agentResponse.Usage };
                    EmitText(finalResponse.Text, finalResponse.ModelId);
                }

                runCt.ThrowIfCancellationRequested();
                if (finalResponse.Messages.Count == 0) { throw new InvalidOperationException("The provider returned no messages."); }
                if (finalResponse.Messages.LastOrDefault()?.Contents.OfType<FunctionCallContent>().Any() == true)
                {
                    throw new InvalidOperationException("The agent reached its model-call budget.");
                }
                var usage = finalResponse.Usage;
                TryEmit(new AgentTurnEvent.Completed([.. finalResponse.Messages.Select(InferenceMapping.FromChatMessage)],
                    usage is null ? null : new(usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount)) { GiReceipt = resonanceProvider.CurrentReceipt });
                TryEmit(new AgentTurnEvent.Finished());
            }
            finally { channel.Writer.TryComplete(); }
        }

        var runTask = RunAgentAsync();
        var runTaskAwaited = false;
        TaskCompletionSource? pendingAck = null;
        try
        {
            while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var item))
                {
                    pendingAck = item.Ack;
                    yield return item.Event;
                    pendingAck?.TrySetResult();
                    pendingAck = null;
                }
            }
            runTaskAwaited = true;
            await runTask.ConfigureAwait(false);
        }
        finally
        {
            pendingAck?.TrySetCanceled(CancellationToken.None);
            await runCts.CancelAsync().ConfigureAwait(false);
            if (!runTaskAwaited)
            {
                try { await runTask.ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (Exception ex) { _logger.LogDebug(ex, "Background ChatClientAgent turn cleanup faulted."); }
            }
        }
    }

    private async ValueTask<object?> InvokeToolAsync(
        FunctionInvocationContext context, TurnPlan effectivePlan, ResolvedModel activeResolved, ModelDescriptor activeDescriptor,
        ChatOptions initialOptions, IReadOnlyList<ChatMessage> knowledgeMessages, List<AIFunction> routableTools, List<AIFunction> allTools,
        List<AITool> activeTools, List<AITool> additionalTools, DigitalBrain.Access.EdgeAuthority? edge, DigitalBrain.Neurons.INeuronProxies? operationProxies,
        Func<TurnCompactionBudget> getBudget, Action<TurnCompactionBudget> setBudget, Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync,
        Action<AgentTurnEvent> tryEmit, CancellationToken invCt)
    {
        var call = context.CallContent;
        await emitAckAsync(new AgentTurnEvent.ToolStarted(call.CallId, call.Name, ToolJson.Serialize(call.Arguments)), invCt).ConfigureAwait(false);
        if (context.Function is UnavailableToolFunction)
        {
            var unavailable = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "tool_unavailable", ["tool"] = call.Name, ["message"] = "This tool is not available in this turn." };
            await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(unavailable)), invCt).ConfigureAwait(false);
            return unavailable;
        }

        object? result = null;
        var serialized = string.Empty;
        ExceptionDispatchInfo? fault = null;
        using var toolSpan = AgentTelemetry.Tool(call, SensitiveTelemetry, (context.Function as ContractTool)?.Schema);
        try
        {
            result = await context.Function.InvokeAsync(context.Arguments, invCt).ConfigureAwait(false);
            invCt.ThrowIfCancellationRequested();
            serialized = ToolJson.Serialize(result);
            AgentTelemetry.Result(toolSpan, serialized, SensitiveTelemetry);
        }
        catch (Exception error) { AgentTelemetry.Failed(toolSpan, error); fault = ExceptionDispatchInfo.Capture(error); }

        if (fault is not null)
        {
            var src = fault.SourceException;
            var cancelled = src is OperationCanceledException;
            var recoverable = src is FileNotFoundException or DirectoryNotFoundException or ArgumentException or JsonException or InvalidOperationException;
            if (cancelled || src is UnauthorizedAccessException || src.Message.Contains("stamped caller", StringComparison.OrdinalIgnoreCase) || !recoverable)
            {
                if (!cancelled) { src.Data["AgentToolFailed"] = true; }
                tryEmit(new AgentTurnEvent.ToolFailed(call.CallId, call.Name, cancelled ? "tool_cancelled" : "tool_failed", cancelled ? "The tool call was interrupted." : src.Message));
                fault.Throw();
            }
            var errPayload = new Dictionary<string, object?> { ["isError"] = true, ["code"] = "tool_error", ["tool"] = call.Name, ["message"] = src.Message };
            await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(errPayload)), invCt).ConfigureAwait(false);
            return errPayload;
        }

        if (string.Equals(context.Function.Name, AgentTools.SearchName, StringComparison.Ordinal))
        {
            AgentToolSet.WidenFromNeuronsSearch(result, serialized, routableTools, activeTools, initialOptions, context.Options, _logger);
            setBudget(TurnCompactionFactory.CalculateBudget(activeResolved, activeDescriptor, context.Options?.Instructions ?? initialOptions.Instructions, activeTools, knowledgeMessages));
        }
        else if (operationProxies is not null && ToolPolicy.TryExtractLaunchedAppId(context.Function.Name, call.Arguments) is { } appId)
        {
            AgentToolSet.WidenOperationsForLaunchedApp(appId, edge, operationProxies, effectivePlan.Conversation, routableTools, allTools, activeTools, additionalTools, initialOptions, context.Options, _logger);
            setBudget(TurnCompactionFactory.CalculateBudget(activeResolved, activeDescriptor, context.Options?.Instructions ?? initialOptions.Instructions, activeTools, knowledgeMessages));
        }
        else if (string.Equals(context.Function.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal)
            || string.Equals(context.Function.Name, AgentToolSet.ActivateArtCraftStudioName, StringComparison.Ordinal))
        {
            setBudget(TurnCompactionFactory.CalculateBudget(activeResolved, activeDescriptor, context.Options?.Instructions ?? initialOptions.Instructions, activeTools, knowledgeMessages));
        }

        var clipped = TurnCompactionFactory.ClipToolPayloadIfNeeded(serialized, getBudget().MaxToolResultChars);
        await emitAckAsync(new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, clipped), invCt).ConfigureAwait(false);
        return ReferenceEquals(clipped, serialized) ? result : clipped;
    }

    internal static (ChatOptions Options, ModelDescriptor Descriptor, TurnPlan EffectivePlan) BuildTurnOptions(
        ModelCatalog catalog, TurnPlan plan, ModelSelection? selection, InferenceOptions? settings, ResolvedModel resolved, List<AITool> activeTools, IReadOnlyList<string>? openApps = null)
    {
        ModelDescriptor descriptor;
        var effectivePlan = plan;
        if (resolved.Provider == AiProvider.Host)
        {
            descriptor = new ModelDescriptor(resolved.Provider.ToString(), resolved.Model, null, resolved.Revision,
                CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported, Temperature: CapabilitySupport.Supported, TopP: CapabilitySupport.Supported);
        }
        else
        {
            descriptor = catalog.Describe(resolved);
            effectivePlan = AdaptPlanToModelCapabilities(plan, descriptor);
            InferenceMapping.ValidateRequest(new InferenceRequest([.. effectivePlan.Transcript, effectivePlan.Input], selection, effectivePlan.Options), descriptor);
        }
        var options = InferenceMapping.CreateOptions(resolved, settings, descriptor);
        var card = KnownModels.Find(resolved.Model);
        var modelLabel = card is not null ? $"{card.Name} (`{resolved.Model}`)" : $"`{resolved.Model}`";
        var runtimeBlock = $"[Live OS Runtime]\n- Active model: {modelLabel} (provider: {resolved.Provider}, reasoning: {resolved.Reasoning ?? "default"})\n- Conversation: `{effectivePlan.Conversation}`\n- Open workspace apps: {(openApps is { Count: > 0 } ? string.Join(", ", openApps) : "chat")}";
        options.Instructions = string.IsNullOrWhiteSpace(effectivePlan.Instructions) ? runtimeBlock : effectivePlan.Instructions.Trim() + "\n\n" + runtimeBlock;
        options.Tools = [.. activeTools];
        options.ToolMode = activeTools.Count == 0 ? ChatToolMode.None : ChatToolMode.Auto;
        return (options, descriptor, effectivePlan);
    }

    private static TurnPlan AdaptPlanToModelCapabilities(TurnPlan plan, ModelDescriptor descriptor)
    {
        if (descriptor.Vision == CapabilitySupport.Supported) { return plan; }
        static AiMessage Strip(AiMessage msg)
        {
            if (!msg.Content.Any(static c => c is AiImage || (c is AiBinary b && (b.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || string.Equals(b.MediaType, "application/pdf", StringComparison.OrdinalIgnoreCase))))) { return msg; }
            return msg with
            {
                Content = [.. msg.Content.Select<AiContent, AiContent>(static c => c switch
                {
                    AiImage img => new AiText($"[Image attachment omitted: active model does not support vision ({img.MediaType ?? "image"})]"),
                    AiBinary bin when bin.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || string.Equals(bin.MediaType, "application/pdf", StringComparison.OrdinalIgnoreCase)
                        => new AiText($"[Binary visual attachment omitted: active model does not support vision ({bin.MediaType})]"),
                    _ => c,
                })],
            };
        }
        return plan with { Transcript = [.. plan.Transcript.Select(Strip)], Input = Strip(plan.Input) };
    }

    private static void CopyChatOptions(ChatOptions src, ChatOptions? dst)
    {
        if (dst is null) { return; }
        dst.ModelId = src.ModelId; dst.Temperature = src.Temperature; dst.TopP = src.TopP; dst.MaxOutputTokens = src.MaxOutputTokens;
        dst.Reasoning = src.Reasoning; dst.ResponseFormat = src.ResponseFormat; dst.AdditionalProperties = src.AdditionalProperties;
        dst.Instructions = src.Instructions; dst.Tools = src.Tools; dst.ToolMode = src.ToolMode;
    }

    private async Task<bool> IsNativeWebSearchEnabledAsync(NeuronSurface restricted, DigitalBrain.Access.EdgeAuthority? edge, string conversation, CancellationToken ct)
    {
        var brain = edge?.Current?.Brain.Value ?? DigitalBrain.Brains.BrainKey.BrainOf(conversation);
        var key = string.IsNullOrWhiteSpace(brain) ? "{brain}/" + IWebSearch.DefaultKey : brain + "/" + IWebSearch.DefaultKey;
        try
        {
            var raw = await restricted.Call(typeof(IWebSearch).FullName!, key, nameof(IWebSearch.Provider), "{}", ct).ConfigureAwait(false);
            return raw is { } v && v.ValueKind switch
            {
                JsonValueKind.Number when v.TryGetInt32(out var code) => code == (int)SearchProvider.Native,
                JsonValueKind.String => Enum.TryParse<SearchProvider>(v.GetString(), ignoreCase: true, out var parsed) && parsed == SearchProvider.Native,
                _ => false,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) { LogWebSearchProviderReadFailed(_logger, error); return false; }
    }

    private async Task<List<ContextEntry>> ReadContexts(string[] keys, string brain, CancellationToken ct)
    {
        if (keys.Length == 0) { return []; }
        var hasGrainFactory = services.GetService<Orleans.IGrainFactory>() is not null;
        var proxies = services.GetService<DigitalBrain.Neurons.INeuronProxies>();
        async Task<IEnumerable<ContextEntry>> Read(string key)
        {
            try
            {
                ContextSnapshot snapshot = readContext is not null ? await readContext(key, ct)
                    : hasGrainFactory || proxies is null ? await SiloNeurons.Get<IAgentContext>(services, key).Read().WaitAsync(ct)
                    : await proxies.Get<IAgentContext>(new DigitalBrain.NeuronId(new DigitalBrain.BrainId(DigitalBrain.Brains.BrainKey.BrainOf(key) is { Length: > 0 } b ? b : brain), "agent-context",
                        key.StartsWith((DigitalBrain.Brains.BrainKey.BrainOf(key) is { Length: > 0 } tb ? tb : brain) + "/", StringComparison.Ordinal) ? key[((DigitalBrain.Brains.BrainKey.BrainOf(key) is { Length: > 0 } tb2 ? tb2 : brain).Length + 1)..] : key)).Read().WaitAsync(ct);
                return snapshot.Entries;
            }
            catch (Exception error) when (error is not OperationCanceledException) { LogContextReadFailed(_logger, error, key); return []; }
        }
        return [.. (await Task.WhenAll(keys.Select(k => Read(Absolute(brain, k))))).SelectMany(static e => e)];
    }

    private async Task<IReadOnlyList<string>> ReadOpenApps(DigitalBrain.Neurons.INeuronProxies proxies, string brainId, CancellationToken ct)
    {
        try
        {
            if (readOpenApps is not null) { return await readOpenApps(brainId, ct).ConfigureAwait(false); }
            if (string.IsNullOrWhiteSpace(brainId)) { return []; }
            var workspace = await proxies.Get<IWorkspace>(new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brainId), IWorkspace.Type, "main")).Read().WaitAsync(ct).ConfigureAwait(false);
            return ToolPolicy.OpenAppsFromWorkspace(workspace);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested) { LogOpenWorkspaceAppsReadFailed(_logger, error); return []; }
    }

    private sealed class SliceChatHistoryProvider(IReadOnlyList<ChatMessage> history) : ChatHistoryProvider
    {
        protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default) => new(history);
    }

    private sealed class CallIdNormalizerChatClient(IChatClient inner, HashSet<string> seenCallIds, List<AITool> additionalTools) : DelegatingChatClient(inner)
    {
        private int _seq;
        public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
            foreach (var msg in response.Messages) { Normalize(msg.Contents); }
            return response;
        }
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { Normalize(update.Contents); yield return update; }
        }
        private void Normalize(IList<AIContent> contents)
        {
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i] is not FunctionCallContent call) { continue; }
                if (string.IsNullOrWhiteSpace(call.CallId) || !seenCallIds.Add(call.CallId))
                {
                    var freshId = $"call_{Interlocked.Increment(ref _seq)}_{Guid.NewGuid().ToString("N")[..8]}";
                    seenCallIds.Add(freshId);
                    contents[i] = call = new FunctionCallContent(freshId, call.Name, call.Arguments);
                }
                if (!additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal))) { additionalTools.Add(new UnavailableToolFunction(call.Name)); }
            }
        }
    }

    private sealed class UnavailableToolFunction(string name) : AIFunction
    {
        public override string Name => name;
        public override string Description => "Placeholder for an unavailable tool call.";
        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken) => ValueTask.FromResult<object?>(null);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: agent turn step failed")]
    private static partial void LogTurnStepFailed(ILogger logger, Exception error);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading IWebSearch.Provider for native search decision")]
    private static partial void LogWebSearchProviderReadFailed(ILogger logger, Exception error);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Context {Context} could not be read; the turn continues without it.")]
    private static partial void LogContextReadFailed(ILogger logger, Exception error, string context);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading open workspace apps for scoped component operations")]
    private static partial void LogOpenWorkspaceAppsReadFailed(ILogger logger, Exception error);
}
