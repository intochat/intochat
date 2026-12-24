using System.Diagnostics;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Modules.AI.Agents.Context;
using IntoChat.Modules.AI.Agents.Tools;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance.Application;
using IntoChat.Modules.Devices;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Agents;

internal sealed partial class AgentTurnLoop(
    IServiceProvider services,
    Func<string, CancellationToken, Task<ContextSnapshot>>? readContext = null,
    Func<string, CancellationToken, Task<IReadOnlyList<string>>>? readOpenApps = null,
    ILogger<AgentTurnLoop>? logger = null,
    ILoggerFactory? loggerFactory = null)
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<AgentTurnLoop>.Instance;

    public bool SensitiveTelemetry { get; set; }

    public static bool IsTrustedInterrupt(ContextEntry entry) => AgentTurnHelpers.IsTrustedInterrupt(entry);

    public static string AgentName(string conversation) => AgentTurnHelpers.AgentName(conversation);

    public Task ExecuteAsync(TurnPlan plan, ITurnSink sink, CancellationToken ct = default)
        => ExecuteAsync(plan, sink, resonanceProvider: null, ct);

    public async Task ExecuteAsync(
        TurnPlan plan, ITurnSink sink, ResonanceContextProvider? resonanceProvider, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(sink);
        using var turn = AgentTelemetry.Turn(plan.AgentName ?? AgentName(plan.Conversation), plan.Conversation, plan.RunId);
        var brain = ResolveBrainScope(plan);
        var contexts = await AgentTurnWorkspaceReader.ReadContextsAsync(services, plan.Contexts, brain, readContext, _logger, ct).ConfigureAwait(false);
        if (contexts.FirstOrDefault(IsTrustedInterrupt) is { } held)
        {
            await sink.EmitAsync(new AgentTurnEvent.TurnFailed(held.Text, Cancelled: true), ct).ConfigureAwait(false);
            return;
        }

        var edge = services.GetService<CallerAuthority>();
        var overrides = contexts.Where(static e => e.EffectiveTags.Contains(ContextTags.Inference)).Select(static e => InferenceOverride.Parse(e.Text)).OfType<InferenceOverride>().ToArray();
        var toolSurface = await AgentTurnToolInvoker.BuildSurfaceAsync(
            services, plan, edge, (b, token) => AgentTurnWorkspaceReader.ReadOpenAppsAsync(services.GetRequiredService<IntoChat.Neurons.INeuronProxies>(), b, readOpenApps, _logger, token), _logger, ct).ConfigureAwait(false);
        var (resolved, client, options, selectedDescriptor, effectivePlan, catalog, selection, settings) = await PrepareTurnSetupAsync(plan, brain, overrides, toolSurface, edge, ct).ConfigureAwait(false);
        var additionalTools = new List<AITool>(toolSurface.AllTools);
        AgentTurnOptionsBuilder.AttachDynamicTools(toolSurface, effectivePlan, resolved, options, additionalTools);
        await sink.EmitAsync(new AgentTurnEvent.ModelSelected(resolved, selectedDescriptor), ct).ConfigureAwait(false);
        client ??= await catalog.CreateClient(effectivePlan.ScopeId, resolved, ct).ConfigureAwait(false);
        var (historyMessages, knowledgeMessages, inputMessage) = BuildTurnMessages(contexts, effectivePlan, toolSurface.ActiveTools, turn);
        var compactionBudget = BuildCompactionBudget(resolved, selectedDescriptor, effectivePlan, options, toolSurface.ActiveTools, knowledgeMessages);
        using var summarizerLease = await AgentTurnOptionsBuilder.TryResolveSummarizerAsync(catalog, effectivePlan.ScopeId, resolved, historyMessages, compactionBudget, _logger, ct).ConfigureAwait(false);
        await ExecutePipelineAsync(
            client, catalog, effectivePlan, selection, settings, resolved, selectedDescriptor, compactionBudget,
            options, historyMessages, knowledgeMessages, inputMessage, toolSurface, additionalTools, edge,
            turn, summarizerLease?.Client, resonanceProvider, sink, ct).ConfigureAwait(false);
    }

    public IAsyncEnumerable<AgentTurnEvent> Run(TurnPlan plan, CancellationToken ct = default)
        => Run(plan, resonanceProvider: null, ct);

    public async IAsyncEnumerable<AgentTurnEvent> Run(
        TurnPlan plan, ResonanceContextProvider? resonanceProvider, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var events = new List<AgentTurnEvent>();
        await ExecuteAsync(plan, new DelegateTurnSink((ev, _) => { events.Add(ev); return ValueTask.CompletedTask; }), resonanceProvider, ct).ConfigureAwait(false);
        foreach (var ev in events) { yield return ev; }
    }

    private async Task<(ResolvedModel Resolved, IChatClient? Client, ChatOptions Options, ModelDescriptor Descriptor, TurnPlan EffectivePlan, ModelCatalog Catalog, ModelSelection? Selection, InferenceOptions? Settings)> PrepareTurnSetupAsync(
        TurnPlan plan, string brain, InferenceOverride[] overrides, ActiveToolSurface toolSurface, CallerAuthority? edge, CancellationToken ct)
    {
        var catalog = services.GetRequiredService<ModelCatalog>();
        var (selection, settings) = MergeSelection(plan, overrides);
        var (resolved, client) = await ResolvePrimaryModelAndClientAsync(catalog, plan.ScopeId, selection, toolSurface.AllTools.Count > 0 || toolSurface.DeferredAppOperationTools.Count > 0, ct).ConfigureAwait(false);
        await AgentTurnToolInvoker.FinalizeActiveToolsAsync(toolSurface, plan, resolved, edge, _logger, ct).ConfigureAwait(false);
        var roots = plan.TrustPosture != IntoChat.Chat.ThreadTrustPosture.CrossBrainShared
            && services.GetService<IntoChat.Modules.Devices.IConsentedFolderRootProvider>() is { } rp
            ? await rp.GetConsentedRootsAsync(brain, ct).ConfigureAwait(false)
            : null;
        var (options, selectedDescriptor, effectivePlan) = AgentTurnOptionsBuilder.BuildTurnOptions(catalog, plan, selection, settings, resolved, toolSurface.ActiveTools, toolSurface.OpenApps, roots);
        return (resolved, client, options, selectedDescriptor, effectivePlan, catalog, selection, settings);
    }

    private static (ModelSelection? Selection, InferenceOptions? Settings) MergeSelection(TurnPlan plan, InferenceOverride[] overrides)
    {
        var (selection, settings) = InferenceMapping.Merge(plan.Model, plan.Options, overrides);
        if (!string.IsNullOrWhiteSpace(plan.Model?.Model) && selection is not null) { selection = selection with { Model = plan.Model.Model }; }
        return (selection, settings);
    }

    private async Task<(ResolvedModel Resolved, IChatClient? Client)> ResolvePrimaryModelAndClientAsync(
        ModelCatalog catalog, string scopeId, ModelSelection? selection, bool hasAnyTools, CancellationToken ct)
    {
        var resolved = await catalog.Resolve(scopeId, selection, hasAnyTools, ct).ConfigureAwait(false);
        if (resolved.Provider != AiProvider.Device) { return (resolved, null); }
        var (deviceClient, unavailableReason) = await catalog.TryCreateDeviceRouteClientAsync(scopeId, resolved, ct).ConfigureAwait(false);
        if (deviceClient is not null) { return (resolved, deviceClient); }
        return (await catalog.ResolveCloudFallbackAsync(scopeId, ModelRole.Chat, selection, hasAnyTools, resolved.Model, unavailableReason ?? "offline", ct).ConfigureAwait(false), null);
    }

    private static (List<ChatMessage> History, List<ChatMessage> Knowledge, ChatMessage Input) BuildTurnMessages(
        List<ContextEntry> contexts, TurnPlan effectivePlan, List<AITool> activeTools, Activity? turn)
    {
        var window = new Conversations.ModelWindow(effectivePlan.Transcript, effectivePlan.TranscriptSources ?? [], effectivePlan.Summary);
        var historyMessages = ConversationGrainHistoryProvider.ProjectWindowMessages(window);
        var knowledgeMessages = contexts.Where(static e => e.EffectiveTags.Length == 0 && e.Text.Length > 0).Select(static e => new ChatMessage(ChatRole.System, e.Text)).ToList();
        if (effectivePlan.FastPath is { } hint && activeTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, hint.Tool, StringComparison.Ordinal)))
        {
            knowledgeMessages.Add(new(ChatRole.System, hint.Instruction));
            turn?.SetTag("intochat.system_one.tool", hint.Tool);
            turn?.SetTag("intochat.system_one.confidence", hint.Confidence);
        }

        return (historyMessages, knowledgeMessages, InferenceMapping.ToChatMessage(effectivePlan.Input));
    }

    private static TurnCompactionBudget BuildCompactionBudget(
        ResolvedModel resolved, ModelDescriptor descriptor, TurnPlan plan, ChatOptions options, List<AITool> activeTools, List<ChatMessage> knowledgeMessages)
    {
        var instructions = string.IsNullOrWhiteSpace(plan.ResonantPlaybookInstructions)
            ? options.Instructions
            : options.Instructions + "\n\n" + plan.ResonantPlaybookInstructions;
        return TurnCompactionFactory.CalculateBudget(resolved, descriptor, instructions, activeTools, knowledgeMessages);
    }

    private async Task ExecutePipelineAsync(
        IChatClient primaryClient, ModelCatalog catalog, TurnPlan effectivePlan, ModelSelection? selection, InferenceOptions? settings,
        ResolvedModel activeResolved, ModelDescriptor activeDescriptor, TurnCompactionBudget activeBudget, ChatOptions initialOptions,
        IReadOnlyList<ChatMessage> historyMessages, IReadOnlyList<ChatMessage> knowledgeMessages, ChatMessage inputMessage,
        ActiveToolSurface toolSurface, List<AITool> additionalTools, CallerAuthority? edge, Activity? turn,
        IChatClient? summarizerClient, ResonanceContextProvider? resonanceProvider, ITurnSink sink, CancellationToken ct)
    {
        Task EmitAckAsync(AgentTurnEvent ev, CancellationToken token) => sink.EmitAsync(ev, token).AsTask();
        ValueTask EmitBufferedAsync(AgentTurnEvent ev, CancellationToken token) => sink.EmitAsync(ev, token);
        var provider = resonanceProvider ?? new ResonanceContextProvider(effectivePlan.ResonantPlaybookInstructions);
        provider.AttachToolSurface(toolSurface.RoutableTools, toolSurface.ActiveTools, additionalTools, effectivePlan.RequireApprovalForWrites);
        using var session = new TurnSession(
            effectivePlan, activeResolved, activeDescriptor, activeBudget, initialOptions, knowledgeMessages,
            toolSurface, additionalTools, edge, SensitiveTelemetry, EmitAckAsync, ev => _ = sink.EmitAsync(ev, CancellationToken.None), _logger, services);
        var failoverClient = CreateFailoverClient(primaryClient, catalog, selection, settings, session);
        using var pipelineClient = BuildPipelineClient(failoverClient, session, provider, EmitBufferedAsync);
        var agent = BuildChatClientAgent(pipelineClient, effectivePlan, initialOptions, historyMessages, knowledgeMessages, toolSurface.ActiveTools, session.Budget, summarizerClient, provider);

        var modelStart = Stopwatch.GetTimestamp();
        var firstTokenRecorded = false;
        ValueTask EmitTextAsync(string? text, string? modelId)
        {
            if (string.IsNullOrEmpty(text) || modelId?.StartsWith("gi-system1:", StringComparison.Ordinal) == true) { return ValueTask.CompletedTask; }
            if (!firstTokenRecorded) { firstTokenRecorded = true; AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(modelStart)); }
            return sink.EmitAsync(new AgentTurnEvent.TextChunk(text), ct);
        }

        var agentSession = await agent.CreateSessionAsync(ct).ConfigureAwait(false);
        ChatResponse finalResponse;
        if (!effectivePlan.Streaming)
        {
            var agentResponse = await agent.RunAsync([inputMessage], agentSession, options: null, ct).ConfigureAwait(false);
            finalResponse = new ChatResponse([.. agentResponse.Messages]) { Usage = agentResponse.Usage };
            await EmitTextAsync(StripToolCallMarkup(finalResponse.Text), finalResponse.ModelId).ConfigureAwait(false);
        }
        else
        {
            var updates = new List<AgentResponseUpdate>();
            await foreach (var update in agent.RunStreamingAsync([inputMessage], agentSession, options: null, ct).ConfigureAwait(false))
            {
                updates.Add(update);
                await EmitTextAsync(StripToolCallMarkup(update.Text), update.AsChatResponseUpdate().ModelId).ConfigureAwait(false);
            }

            finalResponse = updates.Select(static u => u.AsChatResponseUpdate()).ToChatResponse();
        }

        ct.ThrowIfCancellationRequested();
        if (finalResponse.Messages.Count == 0) { throw new InvalidOperationException("The provider returned no messages."); }
        if (finalResponse.Messages.LastOrDefault()?.Contents.OfType<FunctionCallContent>().Any() == true)
        {
            finalResponse.Messages.Add(new ChatMessage(ChatRole.Assistant, "[Reached step budget for this turn; send 'continue' to resume from current progress.]"));
        }

        var usage = finalResponse.Usage;
        await sink.EmitAsync(new AgentTurnEvent.Completed(
            [.. finalResponse.Messages.Select(InferenceMapping.FromChatMessage)],
            usage is null ? null : new(usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount))
        { GiReceipt = provider.CurrentReceipt }, ct).ConfigureAwait(false);
        await sink.EmitAsync(new AgentTurnEvent.Finished(), ct).ConfigureAwait(false);
    }

    internal static string StripToolCallMarkup(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains("<tool_call", StringComparison.OrdinalIgnoreCase)) { return text ?? string.Empty; }
        var pattern = "<tool_call\\b[^>]*>[\\s\\S]*?(?:</" + "tool_call>|$)";
        return System.Text.RegularExpressions.Regex.Replace(text, pattern, string.Empty, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
    }

    private sealed class DelegateTurnSink(Func<AgentTurnEvent, CancellationToken, ValueTask> onEvent) : ITurnSink
    {
        public ValueTask EmitAsync(AgentTurnEvent ev, CancellationToken ct) => onEvent(ev, ct);
    }

    private DeviceFailoverChatClient CreateFailoverClient(
        IChatClient primaryClient, ModelCatalog catalog, ModelSelection? selection, InferenceOptions? settings, TurnSession session)
        => new(primaryClient, async (reason, currentOptions, fallbackCt) =>
        {
            if (session.Resolved.Provider != AiProvider.Device) { throw new DeviceUnavailableException(reason); }
            session.Resolved = await catalog.ResolveCloudFallbackAsync(
                session.EffectivePlan.ScopeId, ModelRole.Chat, selection, session.ToolSurface.AllTools.Count > 0, session.Resolved.Model, reason, fallbackCt).ConfigureAwait(false);
            var roots = session.EffectivePlan.TrustPosture != IntoChat.Chat.ThreadTrustPosture.CrossBrainShared
                && services.GetService<IntoChat.Modules.Devices.IConsentedFolderRootProvider>() is { } rp
                ? await rp.GetConsentedRootsAsync(ResolveBrainScope(session.EffectivePlan), fallbackCt).ConfigureAwait(false) : null;
            var (rebuilt, descriptor, _) = AgentTurnOptionsBuilder.BuildTurnOptions(
                catalog, session.EffectivePlan, selection, settings, session.Resolved, session.ToolSurface.ActiveTools, session.ToolSurface.OpenApps, roots);
            session.Descriptor = descriptor;
            session.RecalculateBudget(rebuilt.Instructions);
            AgentTurnOptionsBuilder.CopyChatOptions(rebuilt, currentOptions);
            await session.EmitAckAsync(new AgentTurnEvent.ModelSelected(session.Resolved, descriptor), fallbackCt).ConfigureAwait(false);
            return (await catalog.CreateClient(session.EffectivePlan.ScopeId, session.Resolved, fallbackCt).ConfigureAwait(false), currentOptions ?? rebuilt);
        });

    private static string ResolveBrainScope(TurnPlan plan)
        => !string.IsNullOrWhiteSpace(plan.ScopeId)
            ? plan.ScopeId
            : Tools.ToolSourceDiscovery.ResolveOwnerBrain(edge: null, plan.Conversation);

    private IChatClient BuildPipelineClient(
        IChatClient failoverClient, TurnSession session, ResonanceContextProvider provider,
        Func<AgentTurnEvent, CancellationToken, ValueTask> emitBufferedAsync)
    {
        var builder = new ChatClientBuilder(failoverClient);
        builder.Use(inner => new CallIdNormalizerChatClient(inner, new HashSet<string>(StringComparer.Ordinal), session.AdditionalTools))
            .UseFunctionInvocation(loggerFactory, cfg =>
            {
                cfg.MaximumIterationsPerRequest = session.EffectivePlan.MaxModelCalls;
                cfg.MaximumConsecutiveErrorsPerRequest = 0;
                cfg.AllowConcurrentInvocation = true;
                cfg.AdditionalTools = session.AdditionalTools;
                cfg.FunctionInvoker = (ctx, invCt) => AgentToolCallMiddleware.InvokeToolWithConcurrencyPolicyAsync(ctx, session, invCt);
            });
        if (AgentTurnOptionsBuilder.IsLocalProvider(session.Resolved.Provider)) { builder.Use(inner => new ToolCallRecoveryChatClient(inner, loggerFactory?.CreateLogger<ToolCallRecoveryChatClient>())); }
        if (loggerFactory is not null) { builder.UseLogging(loggerFactory); }
        return builder.Use(inner => new SystemOneFastPathChatClient(
            inner, provider, provider.TurnContext?.ScopedServices, provider.TurnContext?.Edge ?? session.Edge,
            provider.TurnContext?.CapturedCaller ?? session.Edge?.Current, session.EffectivePlan.Conversation, session.EffectivePlan.RunId, provider.TurnContext?.Seated,
            onEventAsync: (ev, evCt) => ev is AgentTurnEvent.TextChunk ? emitBufferedAsync(ev, evCt).AsTask() : session.EmitAckAsync(ev, evCt))).Build();
    }

    private ChatClientAgent BuildChatClientAgent(
        IChatClient pipelineClient, TurnPlan effectivePlan, ChatOptions initialOptions, IReadOnlyList<ChatMessage> historyMessages,
        IReadOnlyList<ChatMessage> knowledgeMessages, List<AITool> activeTools, TurnCompactionBudget activeBudget,
        IChatClient? summarizerClient, ResonanceContextProvider provider)
    {
        var agentBaseOptions = initialOptions.Clone();
        agentBaseOptions.Tools = null;

        return new ChatClientAgent(pipelineClient, new ChatClientAgentOptions
        {
            Name = effectivePlan.AgentName ?? AgentName(effectivePlan.Conversation),
            ChatOptions = agentBaseOptions,
            UseProvidedChatClientAsIs = true,
            ChatHistoryProvider = new ConversationGrainHistoryProvider(historyMessages, knowledgeMessages),
            AIContextProviders =
            [
                provider,
                new CapabilityBeltContextProvider(activeTools, runtimeInstructions: null, contextMessages: null),
                TurnCompactionFactory.CreateProvider(activeBudget, summarizerClient, effectivePlan.OnCompactionSummary, loggerFactory, effectivePlan.OnCompactionCheckpoint),
            ],
        }, loggerFactory);
    }
}
