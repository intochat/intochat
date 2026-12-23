using System.Diagnostics;
using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Host.Execution;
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

    public IAsyncEnumerable<AgentTurnEvent> Run(TurnPlan plan, CancellationToken ct = default)
        => Run(plan, resonanceProvider: null, ct);

    public async IAsyncEnumerable<AgentTurnEvent> Run(
        TurnPlan plan, ResonanceContextProvider? resonanceProvider, [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        using var turn = AgentTelemetry.Turn(plan.AgentName ?? AgentName(plan.Conversation), plan.Conversation, plan.RunId);
        var brain = IntoChat.Brains.BrainKey.BrainOf(plan.Conversation);
        var contexts = await AgentTurnWorkspaceReader.ReadContextsAsync(services, plan.Contexts, brain, readContext, _logger, ct).ConfigureAwait(false);
        if (contexts.FirstOrDefault(IsTrustedInterrupt) is { } held) { yield return new AgentTurnEvent.TurnFailed(held.Text, Cancelled: true); yield break; }

        var edge = services.GetService<CallerAuthority>();
        var overrides = contexts.Where(static e => e.EffectiveTags.Contains(ContextTags.Inference)).Select(static e => InferenceOverride.Parse(e.Text)).OfType<InferenceOverride>().ToArray();
        var toolSurface = await AgentTurnToolInvoker.BuildSurfaceAsync(
            services, plan, edge, (b, token) => AgentTurnWorkspaceReader.ReadOpenAppsAsync(services.GetRequiredService<IntoChat.Neurons.INeuronProxies>(), b, readOpenApps, _logger, token), _logger, ct).ConfigureAwait(false);
        var (resolved, client, options, selectedDescriptor, effectivePlan, catalog, selection, settings) = await PrepareTurnSetupAsync(plan, brain, overrides, toolSurface, edge, ct).ConfigureAwait(false);
        var additionalTools = new List<AITool>(toolSurface.AllTools);
        AgentTurnOptionsBuilder.AttachDynamicTools(toolSurface, effectivePlan, resolved, options, additionalTools, edge, _logger);
        yield return new AgentTurnEvent.ModelSelected(resolved, selectedDescriptor);
        client = resolved.Provider == AiProvider.Antigravity ? CreateAntigravityClient(brain, effectivePlan.Conversation, resolved) : client;
        client ??= await catalog.CreateClient(effectivePlan.ScopeId, resolved, ct).ConfigureAwait(false);
        var (historyMessages, knowledgeMessages, inputMessage) = BuildTurnMessages(contexts, effectivePlan, toolSurface.ActiveTools, turn);
        var compactionBudget = BuildCompactionBudget(resolved, selectedDescriptor, effectivePlan, options, toolSurface.ActiveTools, knowledgeMessages);
        using var summarizerLease = await AgentTurnOptionsBuilder.TryResolveSummarizerAsync(catalog, effectivePlan.ScopeId, resolved, historyMessages, compactionBudget, _logger, ct).ConfigureAwait(false);
        await foreach (var ev in ExecutePipelineAsync(
            client, catalog, effectivePlan, selection, settings, resolved, selectedDescriptor, compactionBudget,
            options, historyMessages, knowledgeMessages, inputMessage, toolSurface, additionalTools, edge,
            turn, summarizerLease?.Client, resonanceProvider, ct)) { yield return ev; }
    }

    private async Task<(ResolvedModel Resolved, IChatClient? Client, ChatOptions Options, ModelDescriptor Descriptor, TurnPlan EffectivePlan, ModelCatalog Catalog, ModelSelection? Selection, InferenceOptions? Settings)> PrepareTurnSetupAsync(
        TurnPlan plan, string brain, InferenceOverride[] overrides, ActiveToolSurface toolSurface, CallerAuthority? edge, CancellationToken ct)
    {
        var catalog = services.GetRequiredService<ModelCatalog>();
        var (selection, settings) = MergeSelection(plan, overrides);
        var (resolved, client) = await ResolvePrimaryModelAndClientAsync(catalog, plan.ScopeId, selection, toolSurface.AllTools.Count > 0 || toolSurface.DeferredAppOperationTools.Count > 0, ct).ConfigureAwait(false);
        await AgentTurnToolInvoker.FinalizeActiveToolsAsync(toolSurface, plan, resolved, edge, _logger, ct).ConfigureAwait(false);
        var roots = services.GetService<IntoChat.Modules.Devices.IConsentedFolderRootProvider>() is { } rp ? await rp.GetConsentedRootsAsync(brain, ct).ConfigureAwait(false) : null;
        var (options, selectedDescriptor, effectivePlan) = AgentTurnOptionsBuilder.BuildTurnOptions(catalog, plan, selection, settings, resolved, toolSurface.ActiveTools, toolSurface.OpenApps, roots);
        return (resolved, client, options, selectedDescriptor, effectivePlan, catalog, selection, settings);
    }

    private IChatClient CreateAntigravityClient(string brain, string conversation, ResolvedModel resolved)
    {
        var proxies = services.GetRequiredService<IntoChat.Neurons.INeuronProxies>();
        var neuronId = new DigitalBrain.NeuronId(
            new DigitalBrain.BrainId(brain),
            Cli.IAntigravityAgent.TypeName,
            $"{Cli.IAntigravityAgent.DefaultKey}/{conversation}");
        Cli.IAntigravityAgent agent;
        try { agent = proxies.Get<Cli.IAntigravityAgent>(neuronId); }
        catch (InvalidOperationException) when (services.GetService<IChatClient>() is { } hostFallback) { return hostFallback; }
        var enableSensitiveData = SensitiveTelemetry
            || (services.GetService<global::Microsoft.Extensions.Options.IOptionsMonitor<AiRuntimeOptions>>()?.CurrentValue.EnableSensitiveTelemetry ?? false)
            || string.Equals(Environment.GetEnvironmentVariable("OTEL_INSTRUMENTATION_GENAI_CAPTURE_MESSAGE_CONTENT"), "true", StringComparison.OrdinalIgnoreCase);
        var streamPool = services.GetService<Cli.IAntigravityStreamPool>();
        return new AntigravityChatClient(agent, resolved.Model, resolved.Reasoning, streamPool: streamPool)
            .AsBuilder()
            .UseOpenTelemetry(
                loggerFactory: loggerFactory,
                sourceName: null,
                configure: t => t.EnableSensitiveData = enableSensitiveData)
            .Build();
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

    private async IAsyncEnumerable<AgentTurnEvent> ExecutePipelineAsync(
        IChatClient primaryClient, ModelCatalog catalog, TurnPlan effectivePlan, ModelSelection? selection, InferenceOptions? settings,
        ResolvedModel activeResolved, ModelDescriptor activeDescriptor, TurnCompactionBudget activeBudget, ChatOptions initialOptions,
        IReadOnlyList<ChatMessage> historyMessages, IReadOnlyList<ChatMessage> knowledgeMessages, ChatMessage inputMessage,
        ActiveToolSurface toolSurface, List<AITool> additionalTools, CallerAuthority? edge, Activity? turn,
        IChatClient? summarizerClient, ResonanceContextProvider? resonanceProvider, [EnumeratorCancellation] CancellationToken ct)
    {
        var channel = AgentTurnChannelPump.CreateChannel();
        var writer = channel.Writer;
        Task EmitAckAsync(AgentTurnEvent ev, CancellationToken token) => AgentTurnChannelPump.EmitAckAsync(writer, ev, token);
        ValueTask EmitBufferedAsync(AgentTurnEvent ev, CancellationToken token) => AgentTurnChannelPump.EmitBufferedAsync(writer, ev, token);
        var provider = resonanceProvider ?? new ResonanceContextProvider(effectivePlan.ResonantPlaybookInstructions);
        provider.AttachToolSurface(toolSurface.RoutableTools, toolSurface.ActiveTools, additionalTools, effectivePlan.RequireApprovalForWrites);
        var failoverClient = CreateFailoverClient(
            primaryClient, catalog, effectivePlan, selection, settings, knowledgeMessages, toolSurface,
            () => activeResolved, r => activeResolved = r, () => activeDescriptor, d => activeDescriptor = d, b => activeBudget = b, EmitAckAsync);
        using var pipelineClient = BuildPipelineClient(failoverClient, effectivePlan, initialOptions, knowledgeMessages, toolSurface, additionalTools, edge, provider, () => activeResolved, () => activeDescriptor, () => activeBudget, b => activeBudget = b, EmitAckAsync, EmitBufferedAsync, ev => writer.TryWrite((ev, null)));
        var agent = BuildChatClientAgent(pipelineClient, effectivePlan, initialOptions, historyMessages, knowledgeMessages, toolSurface.ActiveTools, activeBudget, summarizerClient, provider);
        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runTask = AgentTurnChannelPump.RunAgentTaskAsync(agent, inputMessage, effectivePlan.Streaming, provider, writer, EmitBufferedAsync, turn, runCts.Token);
        await foreach (var ev in AgentTurnChannelPump.DrainChannelAsync(channel, runTask, runCts, _logger, ct)) { yield return ev; }
    }

    private DeviceFailoverChatClient CreateFailoverClient(
        IChatClient primaryClient, ModelCatalog catalog, TurnPlan effectivePlan, ModelSelection? selection, InferenceOptions? settings,
        IReadOnlyList<ChatMessage> knowledgeMessages, ActiveToolSurface toolSurface,
        Func<ResolvedModel> getResolved, Action<ResolvedModel> setResolved, Func<ModelDescriptor> getDescriptor, Action<ModelDescriptor> setDescriptor,
        Action<TurnCompactionBudget> setBudget, Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync)
        => new(primaryClient, async (reason, currentOptions, fallbackCt) =>
        {
            var resolved = getResolved();
            if (resolved.Provider != AiProvider.Device) { throw new DeviceUnavailableException(reason); }
            resolved = await catalog.ResolveCloudFallbackAsync(effectivePlan.ScopeId, ModelRole.Chat, selection, toolSurface.AllTools.Count > 0, resolved.Model, reason, fallbackCt).ConfigureAwait(false);
            setResolved(resolved);
            var roots = services.GetService<IntoChat.Modules.Devices.IConsentedFolderRootProvider>() is { } rp ? await rp.GetConsentedRootsAsync(IntoChat.Brains.BrainKey.BrainOf(effectivePlan.Conversation), fallbackCt).ConfigureAwait(false) : null;
            var (rebuilt, descriptor, _) = AgentTurnOptionsBuilder.BuildTurnOptions(catalog, effectivePlan, selection, settings, resolved, toolSurface.ActiveTools, toolSurface.OpenApps, roots);
            setDescriptor(descriptor);
            setBudget(TurnCompactionFactory.CalculateBudget(resolved, getDescriptor(), rebuilt.Instructions, toolSurface.ActiveTools, knowledgeMessages));
            AgentTurnOptionsBuilder.CopyChatOptions(rebuilt, currentOptions);
            await emitAckAsync(new AgentTurnEvent.ModelSelected(resolved, descriptor), fallbackCt).ConfigureAwait(false);
            return (await catalog.CreateClient(effectivePlan.ScopeId, resolved, fallbackCt).ConfigureAwait(false), currentOptions ?? rebuilt);
        });

    private IChatClient BuildPipelineClient(
        IChatClient failoverClient, TurnPlan effectivePlan, ChatOptions initialOptions, IReadOnlyList<ChatMessage> knowledgeMessages,
        ActiveToolSurface toolSurface, List<AITool> additionalTools, CallerAuthority? edge, ResonanceContextProvider provider,
        Func<ResolvedModel> getResolved, Func<ModelDescriptor> getDescriptor, Func<TurnCompactionBudget> getBudget, Action<TurnCompactionBudget> setBudget,
        Func<AgentTurnEvent, CancellationToken, Task> emitAckAsync, Func<AgentTurnEvent, CancellationToken, ValueTask> emitBufferedAsync, Action<AgentTurnEvent> tryEmit)
    {
        var writeToolGate = new SemaphoreSlim(1, 1);
        var builder = new ChatClientBuilder(failoverClient);
        builder.Use(inner => new CallIdNormalizerChatClient(inner, new HashSet<string>(StringComparer.Ordinal), additionalTools))
            .UseFunctionInvocation(loggerFactory, cfg =>
            {
                cfg.MaximumIterationsPerRequest = effectivePlan.MaxModelCalls;
                cfg.MaximumConsecutiveErrorsPerRequest = 0;
                cfg.AllowConcurrentInvocation = true;
                cfg.AdditionalTools = additionalTools;
                cfg.FunctionInvoker = (ctx, invCt) => AgentToolCallMiddleware.InvokeToolWithConcurrencyPolicyAsync(
                    ctx, writeToolGate, effectivePlan, getResolved(), getDescriptor(), initialOptions, knowledgeMessages, toolSurface, additionalTools, edge, SensitiveTelemetry,
                    getBudget, setBudget, emitAckAsync, tryEmit, _logger, invCt, services);
            });
        if (AgentTurnOptionsBuilder.IsLocalProvider(getResolved().Provider)) { builder.Use(inner => new ToolCallRecoveryChatClient(inner, loggerFactory?.CreateLogger<ToolCallRecoveryChatClient>())); }
        if (loggerFactory is not null) { builder.UseLogging(loggerFactory); }
        return builder.Use(inner => new SystemOneFastPathChatClient(
            inner, provider, provider.TurnContext?.ScopedServices, provider.TurnContext?.Edge ?? edge,
            provider.TurnContext?.CapturedCaller ?? edge?.Current, effectivePlan.Conversation, effectivePlan.RunId, provider.TurnContext?.Seated,
            onEventAsync: (ev, evCt) => ev is AgentTurnEvent.TextChunk ? emitBufferedAsync(ev, evCt).AsTask() : emitAckAsync(ev, evCt))).Build();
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
