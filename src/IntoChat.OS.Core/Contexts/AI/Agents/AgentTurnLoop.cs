using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Surface;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Agents;

// Providers propose calls; this is the single, bounded agent invocation façade backed by Microsoft.Agents.AI (ChatClientAgent).
// It is pulled, not pushed: the consumer persists each event before asking for the next, so nothing external starts
// before the agent has written what came before it. A failure becomes the last event; Run never throws.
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
            // An async iterator does not carry Activity.Current between steps; each step runs under the turn so its spans nest.
            if (turn is not null) { Activity.Current = turn; }
            try { if (!await steps.MoveNextAsync()) { break; } }
            catch (Exception error)
            {
                // Only the run's own token makes a cancellation; a provider or tool timing out is a failure.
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

    // "{brain}/{app}/conversations/{id}" names the agent after its app; a key with no app segment names itself.
    internal static string AgentName(string conversation)
    {
        var parts = conversation.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : conversation;
    }

    // A cross-brain shared thread confines the caller-derived surface to [RoomSafe] contracts; an owner-trusted thread does not filter.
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
        // An interrupt from a user or the platform stops the turn before anything else is prepared; one written by an app or the model is not an order.
        if (contexts.FirstOrDefault(IsTrustedInterrupt) is { } interrupt)
        {
            yield return new AgentTurnEvent.TurnFailed("Blocked: " + interrupt.Text, false);
            yield break;
        }

        var overrides = contexts
            .Where(entry => entry.EffectiveTags.Contains(ContextTags.Inference))
            .Select(entry => InferenceOverride.Parse(entry.Text))
            .ToArray();
        var surface = services.GetService<NeuronSurface>();
        DigitalBrain.Access.EdgeAuthority? edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
        // The callable tool surface is derived from the live brain catalog for the stamped caller's agent through the kernel
        // access oracle (never from an authored contract list); a cross-brain shared thread filters it to [RoomSafe] contracts.
        var contractTools = new List<ContractTool>();
        var routableTools = new List<AIFunction>();
        var allTools = new List<AIFunction>();
        var activeTools = new List<AITool>();
        NeuronSurface? restricted = null;
        IReadOnlyList<AIFunction> meta = [];
        Type[] contractTypes = [];
        if (plan.OnlyTools is null
            && surface is { CanObserve: true }
            && AgentTools.AgentCaller(edge, plan.Conversation) is { } agentCaller)
        {
            var roomFiltered = await surface.ForCallerAsync(agentCaller, RoomFilter(plan), ct).ConfigureAwait(false);
            IReadOnlyList<string> callable = await roomFiltered.Contracts(ct).ConfigureAwait(false);
            // Authority contracts (secrets, confirmations, identity internals) stay off the agent surface even when the raw access
            // level would allow an in-cluster hop: the one metadata helper decides, like script discovery.
            callable = [.. callable.Where(name => !IntoChat.OS.Host.Surface.NeuronContractDiscovery.IsAuthorityOrInternal(roomFiltered.FindContract(name)))];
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
                    var sourceTools = await ToolSourceTools.For(restricted, contractTypes, edge, plan.Conversation, ct, _logger);
                    routableTools.AddRange(sourceTools);
                }
                allTools.AddRange(meta);
                allTools.AddRange(routableTools);
            }
        }

        if (plan.ToolSources is { Length: > 0 } scopedKeys && surface is not null)
        {
            edge ??= services.GetService<DigitalBrain.Access.EdgeAuthority>();
            var scopedTools = await ToolSourceTools.ForKeys(surface, scopedKeys, edge, plan.Conversation, ct, _logger);
            routableTools.AddRange(scopedTools);
            allTools.AddRange(scopedTools);
        }

        if (plan.OnlyTools is { } onlyTools)
        {
            routableTools.AddRange(onlyTools);
            allTools.AddRange(onlyTools);
        }

        DigitalBrain.Neurons.INeuronProxies? operationProxies = null;
        IReadOnlyList<string> openApps = [];
        List<AIFunction> deferredAppOperationTools = [];
        if (plan.IncludeComponentOperations && services.GetService<DigitalBrain.Neurons.INeuronProxies>() is { } proxies)
        {
            operationProxies = proxies;
            edge ??= services.GetService<DigitalBrain.Access.EdgeAuthority>();
            var brainId = DigitalBrain.Brains.BrainKey.BrainOf(plan.Conversation);
            openApps = await ReadOpenApps(proxies, brainId, ct);
            var allowedApps = ToolPolicy.AppsForAssistant(plan.AlwaysOnOperationApps, openApps, plan.OpenedOperationApps);
            var operationTools = AgentTools.Operations(edge, proxies, plan.Conversation, allowedApps, _logger);
            routableTools.AddRange(operationTools);
            allTools.AddRange(operationTools);

            // Index installed first-party app operations in the deferred catalog so tools_search (e.g. "markdraw")
            // or Graph B PreferredToolNames can activate a closed app's operations in 1 step without bloating initial activeTools.
            var openNames = operationTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var installedOp in AgentTools.AllInstalledOperations(edge, proxies, plan.Conversation, _logger))
            {
                if (openNames.Add(installedOp.Name))
                {
                    deferredAppOperationTools.Add(installedOp);
                }
            }
        }

        var catalog = services.GetRequiredService<ModelCatalog>();
        var (selection, settings) = InferenceMapping.Merge(plan.Model, plan.Options, overrides);
        if (!string.IsNullOrWhiteSpace(plan.Model?.Model) && selection is not null)
        {
            selection = selection with { Model = plan.Model.Model };
        }
        var hasAnyTools = allTools.Count > 0 || deferredAppOperationTools.Count > 0;
        var resolved = await catalog.Resolve(plan.ScopeId, selection, hasAnyTools, ct);
        IChatClient? client = null;
        if (resolved.Provider == AiProvider.Device)
        {
            var (deviceClient, unavailableReason) = await catalog.TryCreateDeviceRouteClientAsync(plan.ScopeId, resolved, ct);
            if (deviceClient is not null)
            {
                client = deviceClient;
            }
            else
            {
                resolved = await catalog.ResolveCloudFallbackAsync(
                    plan.ScopeId, ModelRole.Chat, selection, hasAnyTools, resolved.Model, unavailableReason ?? "offline", ct);
            }
        }

        if (restricted is not null || routableTools.Count > 0 || deferredAppOperationTools.Count > 0)
        {
            var useNativeWebSearch = restricted is not null
                && resolved.Provider == AiProvider.Anthropic
                && Array.Exists(contractTypes, static c => c == typeof(IWebSearch))
                && await IsNativeWebSearchEnabledAsync(restricted, edge, plan.Conversation, ct);
            if (useNativeWebSearch)
            {
                contractTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                routableTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                allTools.RemoveAll(AgentToolSet.IsWebSearchTool);
            }

            if (restricted is not null
                && Array.Exists(contractTypes, static c => c == typeof(IntoChat.OS.Modules.Flutter.Screens.IDynamicScreen)))
            {
                var existingNames = routableTools.Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var screenTool in AgentToolSet.CreateCoreScreenTools(restricted, edge, plan.Conversation))
                {
                    if (existingNames.Add(screenTool.Name))
                    {
                        routableTools.Add(screenTool);
                        allTools.Add(screenTool);
                    }
                }
            }

            var isLocalModel = resolved.Provider is AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.Device;
            var inputText = string.Join(" ", plan.Input.Content.OfType<AiText>().Select(static part => part.Text));
            var routed = AgentToolSet.SelectInitial(
                routableTools,
                inputText,
                plan.FastPath,
                hasMetaDiscovery: meta.Count > 0,
                preferredToolNames: plan.PreferredToolNames,
                maxActiveTools: isLocalModel ? AgentToolSet.LocalModelMaxActiveTools : null);
            if (deferredAppOperationTools.Count > 0)
            {
                routableTools.AddRange(deferredAppOperationTools);
                allTools.AddRange(deferredAppOperationTools);
            }

            activeTools.AddRange(meta);
            foreach (var fn in routed)
            {
                var readOnly = (fn as ContractTool)?.Schema.ReadOnly ?? false;
                activeTools.Add(ToolApproval.WithApprovalIfNeeded(fn, readOnly, plan.RequireApprovalForWrites));
            }

            if (deferredAppOperationTools.Count > 0 && plan.PreferredToolNames is { Length: > 0 } resonantNames)
            {
                var activeSet = activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
                foreach (var name in resonantNames.Take(6))
                {
                    if (deferredAppOperationTools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal)) is { } deferredHit
                        && activeSet.Add(deferredHit.Name))
                    {
                        activeTools.Add(ToolApproval.WithApprovalIfNeeded(deferredHit, readOnly: false, plan.RequireApprovalForWrites));
                    }
                }
            }

            if (useNativeWebSearch)
            {
                activeTools.Add(new HostedWebSearchTool());
            }
        }

        var (options, selectedDescriptor, effectivePlan) = BuildTurnOptions(catalog, plan, selection, settings, resolved, activeTools, openApps);
        if (routableTools.Count > activeTools.OfType<AIFunction>().Count() && (meta.Count > 0 || deferredAppOperationTools.Count > 0))
        {
            var searchFn = AgentToolSet.CreateToolsSearchFunction(routableTools, activeTools, options);
            allTools.Add(searchFn);
            activeTools.Add(searchFn);
            if (resolved.Provider is AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.Device)
            {
                AgentToolSet.CapForLocalModel(activeTools, effectivePlan.FastPath);
            }
            options.Tools = [.. activeTools];
            options.ToolMode = ChatToolMode.Auto;
        }
        else if (resolved.Provider is AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.Device
            && activeTools.Count > AgentToolSet.LocalModelMaxActiveTools)
        {
            AgentToolSet.CapForLocalModel(activeTools, effectivePlan.FastPath);
            options.Tools = [.. activeTools];
        }

        yield return new AgentTurnEvent.ModelSelected(resolved, selectedDescriptor);
        client ??= await catalog.CreateClient(effectivePlan.ScopeId, resolved, ct);

        var historyMessages = new List<ChatMessage>(effectivePlan.Transcript.Length + 1);
        if (!string.IsNullOrWhiteSpace(effectivePlan.Summary))
        {
            historyMessages.Add(new(ChatRole.System, "Earlier conversation summary:\n" + effectivePlan.Summary.Trim()));
        }
        historyMessages.AddRange(effectivePlan.Transcript.Select(InferenceMapping.ToChatMessage));

        var knowledgeMessages = new List<ChatMessage>();
        // Only untagged entries are knowledge for the model; tagged ones are acted on above or belong to other consumers.
        foreach (var entry in contexts.Where(entry => entry.EffectiveTags.Length == 0 && entry.Text.Length > 0))
        {
            knowledgeMessages.Add(new(ChatRole.System, entry.Text));
        }
        if (effectivePlan.FastPath is { } hint && activeTools.OfType<AIFunction>().Any(tool => string.Equals(tool.Name, hint.Tool, StringComparison.Ordinal)))
        {
            knowledgeMessages.Add(new(ChatRole.System, hint.Instruction));
            turn?.SetTag("intochat.system_one.tool", hint.Tool);
            turn?.SetTag("intochat.system_one.confidence", hint.Confidence);
        }

        var inputMessage = InferenceMapping.ToChatMessage(effectivePlan.Input);
        var additionalTools = new List<AITool>(allTools);
        if (restricted is not null
            && Array.Exists(contractTypes, static c => c == typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio))
            && Array.Exists(contractTypes, static c => string.Equals(c.FullName, "IntoChat.OS.Modules.Mcp.IMcpToolConnection", StringComparison.Ordinal)))
        {
            var activateStudioFn = AgentToolSet.CreateActivateArtCraftStudioFunction(
                restricted,
                edge,
                plan.Conversation,
                routableTools,
                allTools,
                activeTools,
                additionalTools,
                options,
                _logger);
            allTools.Add(activateStudioFn);
            activeTools.Add(activateStudioFn);
            additionalTools.Add(activateStudioFn);
            options.Tools = [.. activeTools];
        }

        var compactionBudget = TurnCompactionFactory.CalculateBudget(
            resolved,
            selectedDescriptor,
            string.IsNullOrWhiteSpace(effectivePlan.ResonantPlaybookInstructions)
                ? options.Instructions
                : options.Instructions + "\n\n" + effectivePlan.ResonantPlaybookInstructions,
            activeTools,
            knowledgeMessages);

        ResolvedRoleClient? summarizerLease = null;
        var estimatedHistoryChars = historyMessages.Sum(static m => m.Text?.Length ?? 0);
        var needsSummarizer = historyMessages.Count >= compactionBudget.SummarizeMessageThreshold
            || (estimatedHistoryChars / 3) >= compactionBudget.SummarizeThresholdTokens;
        if (needsSummarizer)
        {
            try
            {
                var scopeBrain = DigitalBrain.Brains.BrainScope.IsValidId(effectivePlan.ScopeId)
                    ? new DigitalBrain.BrainId(effectivePlan.ScopeId)
                    : (DigitalBrain.BrainId?)null;
                summarizerLease = await catalog.ResolveRoleClientAsync(scopeBrain, ModelRole.Fast, requiresTools: false, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "Fast summarizer role client unavailable; falling back to active turn client for compaction.");
            }
        }

        try
        {
            await foreach (var ev in InoAgentRuntime.ExecuteAsync(
                client,
                catalog,
                effectivePlan,
                selection,
                settings,
                resolved,
                selectedDescriptor,
                compactionBudget,
                options,
                historyMessages,
                knowledgeMessages,
                inputMessage,
                routableTools,
                allTools,
                activeTools,
                additionalTools,
                openApps,
                edge,
                operationProxies,
                SensitiveTelemetry,
                turn,
                _logger,
                loggerFactory,
                summarizerClient: summarizerLease?.Client ?? (needsSummarizer ? client : null),
                onCompactionSummary: effectivePlan.OnCompactionSummary,
                ct: ct))
            {
                yield return ev;
            }
        }
        finally
        {
            summarizerLease?.Dispose();
        }
    }

    internal static (ChatOptions Options, ModelDescriptor Descriptor, TurnPlan EffectivePlan) BuildTurnOptions(
        ModelCatalog catalog,
        TurnPlan plan,
        ModelSelection? selection,
        InferenceOptions? settings,
        ResolvedModel resolved,
        List<AITool> activeTools,
        IReadOnlyList<string>? openApps = null)
    {
        ModelDescriptor descriptor;
        ChatOptions options;
        var effectivePlan = plan;
        if (resolved.Provider == AiProvider.Host)
        {
            descriptor = new ModelDescriptor(resolved.Provider.ToString(), resolved.Model, null,
                resolved.Revision, CapabilitySupport.Supported, CapabilitySupport.Supported, CapabilitySupport.Supported,
                Temperature: CapabilitySupport.Supported, TopP: CapabilitySupport.Supported);
            options = InferenceMapping.CreateOptions(resolved, settings, descriptor);
        }
        else
        {
            descriptor = catalog.Describe(resolved);
            effectivePlan = AdaptPlanToModelCapabilities(plan, descriptor);
            InferenceMapping.ValidateRequest(new InferenceRequest([.. effectivePlan.Transcript, effectivePlan.Input], selection, effectivePlan.Options), descriptor);
            options = InferenceMapping.CreateOptions(resolved, settings, descriptor);
        }

        options.Instructions = BuildRuntimeInstructions(effectivePlan, resolved, openApps);
        options.Tools = [.. activeTools];
        options.ToolMode = activeTools.Count == 0 ? ChatToolMode.None : ChatToolMode.Auto;
        return (options, descriptor, effectivePlan);
    }

    private static TurnPlan AdaptPlanToModelCapabilities(TurnPlan plan, ModelDescriptor descriptor)
    {
        if (descriptor.Vision == CapabilitySupport.Supported)
        {
            return plan;
        }

        static AiMessage StripVisionMedia(AiMessage msg)
        {
            if (!msg.Content.Any(static c => c is AiImage || (c is AiBinary b && (b.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || string.Equals(b.MediaType, "application/pdf", StringComparison.OrdinalIgnoreCase)))))
            {
                return msg;
            }

            var filtered = msg.Content
                .Select<AiContent, AiContent>(static c => c switch
                {
                    AiImage img => new AiText($"[Image attachment omitted: active model does not support vision ({img.MediaType ?? "image"})]"),
                    AiBinary bin when bin.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || string.Equals(bin.MediaType, "application/pdf", StringComparison.OrdinalIgnoreCase)
                        => new AiText($"[Binary visual attachment omitted: active model does not support vision ({bin.MediaType})]"),
                    _ => c,
                })
                .ToArray();
            return msg with { Content = filtered };
        }

        return plan with
        {
            Transcript = [.. plan.Transcript.Select(StripVisionMedia)],
            Input = StripVisionMedia(plan.Input),
        };
    }

    private static string? BuildRuntimeInstructions(TurnPlan plan, ResolvedModel resolved, IReadOnlyList<string>? openApps)
    {
        var card = KnownModels.Find(resolved.Model);
        var modelLabel = card is not null ? $"{card.Name} (`{resolved.Model}`)" : $"`{resolved.Model}`";
        var openSummary = openApps is { Count: > 0 } ? string.Join(", ", openApps) : "chat";
        var runtimeBlock =
            $"[Live OS Runtime]\n" +
            $"- Active model: {modelLabel} (provider: {resolved.Provider}, reasoning: {resolved.Reasoning ?? "default"})\n" +
            $"- Conversation: `{plan.Conversation}`\n" +
            $"- Open workspace apps: {openSummary}";

        return string.IsNullOrWhiteSpace(plan.Instructions)
            ? runtimeBlock
            : plan.Instructions.Trim() + "\n\n" + runtimeBlock;
    }

    internal static bool IsTrustedInterrupt(ContextEntry entry)
        => entry.EffectiveTags.Contains(ContextTags.Interrupt) && entry.Provenance?.Trust is ContextTrust.User or ContextTrust.Platform;

    private async Task<bool> IsNativeWebSearchEnabledAsync(
        NeuronSurface restricted,
        DigitalBrain.Access.EdgeAuthority? edge,
        string conversation,
        CancellationToken ct)
    {
        var brain = edge?.Current?.Brain.Value ?? DigitalBrain.Brains.BrainKey.BrainOf(conversation);
        var key = string.IsNullOrWhiteSpace(brain) ? "{brain}/" + IWebSearch.DefaultKey : brain + "/" + IWebSearch.DefaultKey;
        try
        {
            var raw = await restricted.Call(typeof(IWebSearch).FullName!, key, nameof(IWebSearch.Provider), "{}", ct).ConfigureAwait(false);
            return raw is { } value && value.ValueKind switch
            {
                JsonValueKind.Number when value.TryGetInt32(out var code) => code == (int)SearchProvider.Native,
                JsonValueKind.String => Enum.TryParse<SearchProvider>(value.GetString(), ignoreCase: true, out var parsed) && parsed == SearchProvider.Native,
                _ => false,
            };
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogWebSearchProviderReadFailed(_logger, error);
            return false;
        }
    }

    // A context that is missing or fails leaves the turn without it rather than failing the turn.
    // A key that starts with "context/" is relative to the agent's own brain.
    internal static string Absolute(string brain, string key)
        => key.StartsWith("context/", StringComparison.Ordinal) ? ContextKeys.Of(brain, key["context/".Length..]) : key;

    private async Task<List<ContextEntry>> ReadContexts(string[] keys, string brain, CancellationToken ct)
    {
        if (keys.Length == 0) { return []; }
        var hasGrainFactory = services.GetService<Orleans.IGrainFactory>() is not null;
        var proxies = services.GetService<DigitalBrain.Neurons.INeuronProxies>();
        async Task<IEnumerable<ContextEntry>> Read(string key)
        {
            try
            {
                ContextSnapshot snapshot;
                if (readContext is not null)
                {
                    snapshot = await readContext(key, ct);
                }
                else if (hasGrainFactory)
                {
                    snapshot = await SiloNeurons.Get<IAgentContext>(services, key).Read().WaitAsync(ct);
                }
                else if (proxies is not null)
                {
                    var targetBrain = DigitalBrain.Brains.BrainKey.BrainOf(key);
                    if (string.IsNullOrWhiteSpace(targetBrain))
                    {
                        targetBrain = brain;
                    }
                    var contextKey = !string.IsNullOrWhiteSpace(targetBrain) && key.StartsWith(targetBrain + "/", StringComparison.Ordinal)
                        ? key[(targetBrain.Length + 1)..]
                        : key;
                    var contextId = new DigitalBrain.NeuronId(new DigitalBrain.BrainId(targetBrain), "agent-context", contextKey);
                    snapshot = await proxies.Get<IAgentContext>(contextId).Read().WaitAsync(ct);
                }
                else
                {
                    snapshot = await SiloNeurons.Get<IAgentContext>(services, key).Read().WaitAsync(ct);
                }
                return snapshot.Entries;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogContextReadFailed(_logger, error, key);
                return [];
            }
        }
        return [.. (await Task.WhenAll(keys.Select(key => Read(Absolute(brain, key))))).SelectMany(entries => entries)];
    }

    private async Task<IReadOnlyList<string>> ReadOpenApps(
        DigitalBrain.Neurons.INeuronProxies proxies,
        string brainId,
        CancellationToken ct)
    {
        try
        {
            if (readOpenApps is not null)
            {
                return await readOpenApps(brainId, ct).ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(brainId))
            {
                return [];
            }

            var workspaceId = new DigitalBrain.NeuronId(new DigitalBrain.BrainId(brainId), IWorkspace.Type, "main");
            var workspace = await proxies.Get<IWorkspace>(workspaceId).Read().WaitAsync(ct).ConfigureAwait(false);
            return ToolPolicy.OpenAppsFromWorkspace(workspace);
        }
        catch (Exception error) when (error is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogOpenWorkspaceAppsReadFailed(_logger, error);
            return [];
        }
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
