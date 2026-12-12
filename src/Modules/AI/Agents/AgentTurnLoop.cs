using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;
using System.Threading.Channels;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Log;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Flutter.Workspace;
using IntoChat.OS.Modules.Web;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Surface;

namespace IntoChat.OS.Modules.AI.Agents;

// Providers propose calls; this is the single, bounded tool invocation loop. It is pulled, not
// pushed: the consumer persists each event before asking for the next, so nothing external starts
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
            if (turn is not null) { System.Diagnostics.Activity.Current = turn; }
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
        if (failure is not null) { turn?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, failure.Message); yield return failure; }
    }

    internal static IReadOnlyList<AIFunction> Boosted(IReadOnlyList<AIFunction> routed, IReadOnlyList<AIFunction> pool, string[]? preferredContracts, SystemOneHint? fastPath)
        => AgentToolSet.Boosted(routed, pool, preferredContracts, fastPath);

    // "{brain}/{app}/conversations/{id}" names the agent after its app; a key with no app segment names itself.
    internal static string AgentName(string conversation)
    {
        var parts = conversation.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : conversation;
    }

    private bool SensitiveTelemetry => services.GetService<IOptions<AIOptions>>()?.Value.Telemetry.EnableSensitiveData ?? false;

    private async IAsyncEnumerable<AgentTurnEvent> Steps(TurnPlan plan, Activity? turn, [EnumeratorCancellation] CancellationToken ct)
    {
        if (plan.MaxModelCalls is < 1 or > 512) { throw new ArgumentOutOfRangeException(nameof(plan), "MaxModelCalls must be between 1 and 512."); }
        if (plan.Contracts.Distinct(StringComparer.Ordinal).Count() != plan.Contracts.Length) { throw new ArgumentException("Contracts must be unique.", nameof(plan)); }
        if (plan.OnlyTools is not null && (plan.Contracts.Length > 0 || plan.ToolSources is not null || plan.IncludeComponentOperations))
        {
            throw new ArgumentException("A plan restricted to OnlyTools cannot also compose contracts, tool sources or component operations.", nameof(plan));
        }
        yield return new AgentTurnEvent.Started(plan.RunId);
        string? currentCall = null;
        var contexts = await ReadContexts(plan.Contexts, DigitalBrain.Brains.BrainKey.BrainOf(plan.Conversation), ct);
        // An interrupt from a user or the platform stops the turn before anything else is prepared; one written by an app or the model is not an order.
        if (contexts.FirstOrDefault(IsTrustedInterrupt) is { } interrupt)
        {
            yield return new AgentTurnEvent.TurnFailed("Blocked: " + interrupt.Text, false);
            yield break;
        }
        var overrides = contexts.Where(entry => entry.EffectiveTags.Contains(ContextTags.Inference)).Select(entry => InferenceOverride.Parse(entry.Text)).ToArray();
        var surface = services.GetService<NeuronSurface>();
        // B06: Callable tools come from the agent definition's declared contracts, scoped ToolSources, and installed components' operations; context entries never widen tools.
        string[] composed = surface is null
            ? []
            : [.. plan.Contracts.Select(surface.CurrentName).Distinct(StringComparer.Ordinal)];
        var contractTools = new List<ContractTool>();
        var routableTools = new List<AIFunction>();
        var allTools = new List<AIFunction>();
        var activeTools = new List<AITool>();
        NeuronSurface? restricted = null;
        DigitalBrain.Access.EdgeAuthority? edge = null;
        IReadOnlyList<AIFunction> meta = [];
        if (composed.Length > 0 && surface is { CanObserve: true })
        {
            var hosted = (await surface.Contracts(ct)).ToHashSet(StringComparer.Ordinal);
            composed = [.. composed.Where(hosted.Contains)];
            if (composed.Length > 0)
            {
                restricted = await surface.Restrict(composed, ct);
                edge = services.GetService<DigitalBrain.Access.EdgeAuthority>();
                meta = AgentTools.Meta(edge, restricted, plan.Conversation);
                Type[] contractTypes = [.. composed.Select(surface.FindContract)];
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
        }

        var catalog = services.GetRequiredService<ModelCatalog>();
        var (selection, settings) = InferenceMapping.Merge(plan.Model, plan.Options, overrides);
        if (!string.IsNullOrWhiteSpace(plan.Model?.Model) && selection is not null)
        {
            selection = selection with { Model = plan.Model.Model };
        }
        var resolved = await catalog.Resolve(plan.ScopeId, selection, allTools.Count > 0, ct);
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
                    plan.ScopeId, ModelRole.Chat, selection, allTools.Count > 0, resolved.Model, unavailableReason ?? "offline", ct);
            }
        }

        if (restricted is not null || routableTools.Count > 0)
        {
            var useNativeWebSearch = restricted is not null
                && resolved.Provider == AiProvider.Anthropic
                && composed.Contains(typeof(IWebSearch).FullName!, StringComparer.Ordinal)
                && await IsNativeWebSearchEnabledAsync(restricted, edge, plan.Conversation, ct);
            if (useNativeWebSearch)
            {
                contractTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                routableTools.RemoveAll(AgentToolSet.IsWebSearchTool);
                allTools.RemoveAll(AgentToolSet.IsWebSearchTool);
            }

            var inputText = string.Join(" ", plan.Input.Content.OfType<AiText>().Select(static part => part.Text));
            var routed = AgentToolSet.SelectInitial(routableTools, inputText, plan.PreferredContracts, plan.FastPath, hasMetaDiscovery: meta.Count > 0);
            activeTools.AddRange(meta);
            activeTools.AddRange(routed);
            if (useNativeWebSearch)
            {
                activeTools.Add(new HostedWebSearchTool());
            }
        }

        var (options, selectedDescriptor, effectivePlan) = BuildTurnOptions(catalog, plan, selection, settings, resolved, activeTools, openApps);
        if (routableTools.Count > activeTools.OfType<AIFunction>().Count() && meta.Count > 0)
        {
            var searchFn = AgentToolSet.CreateToolsSearchFunction(routableTools, activeTools, options);
            allTools.Add(searchFn);
            activeTools.Add(searchFn);
            options.Tools = [.. activeTools];
        }
        yield return new AgentTurnEvent.ModelSelected(resolved, selectedDescriptor);
        client ??= await catalog.CreateClient(effectivePlan.ScopeId, resolved, ct);
        var messages = new List<ChatMessage>();
        if (!string.IsNullOrWhiteSpace(effectivePlan.Summary))
        {
            messages.Add(new(ChatRole.System, "Earlier conversation summary:\n" + effectivePlan.Summary.Trim()));
        }
        // Only untagged entries are knowledge for the model; tagged ones are acted on above or belong to other consumers.
        foreach (var entry in contexts.Where(entry => entry.EffectiveTags.Length == 0 && entry.Text.Length > 0)) { messages.Add(new(ChatRole.System, entry.Text)); }
        if (effectivePlan.FastPath is { } hint && activeTools.OfType<AIFunction>().Any(tool => string.Equals(tool.Name, hint.Tool, StringComparison.Ordinal)))
        {
            messages.Add(new(ChatRole.System, hint.Instruction));
            turn?.SetTag("intochat.system_one.tool", hint.Tool);
            turn?.SetTag("intochat.system_one.confidence", hint.Confidence);
        }
        messages.AddRange(effectivePlan.Transcript.Select(InferenceMapping.ToChatMessage));
        messages.Add(InferenceMapping.ToChatMessage(effectivePlan.Input));

        var pump = new TurnEventPump();
        var calls = new HashSet<string>(StringComparer.Ordinal);
        var additionalTools = new List<AITool>(allTools);
        if (restricted is not null
            && composed.Contains(typeof(IntoChat.OS.Modules.ArtCraft.IArtCraftStudio).FullName!, StringComparer.Ordinal)
            && composed.Contains("IntoChat.OS.Modules.Mcp.IMcpToolConnection", StringComparer.Ordinal))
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
        var modelClient = new TurnModelClient(
            client,
            catalog,
            effectivePlan,
            selection,
            settings,
            resolved,
            allTools,
            activeTools,
            additionalTools,
            calls,
            pump,
            turn,
            openApps);
        client = null; // Ownership transferred to modelClient / invokingClient.

        using var pumpCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runCt = pumpCts.Token;

        var budgetExhausted = false;
        async Task RunInvokingLoopAsync()
        {
            if (turn is not null) { Activity.Current = turn; }
            try
            {
                using var invokingClient = new ChatClientBuilder(modelClient)
                    .UseFunctionInvocation(loggerFactory, cfg =>
                    {
                        cfg.MaximumIterationsPerRequest = plan.MaxModelCalls;
                        cfg.MaximumConsecutiveErrorsPerRequest = 0;
                        cfg.AllowConcurrentInvocation = false;
                        cfg.AdditionalTools = additionalTools;
                        cfg.FunctionInvoker = async (context, invocationCt) =>
                        {
                            var call = context.CallContent;
                            // The consumer persists the started call before pulling the next event, so the tool never runs unrecorded.
                            await pump.EmitAndAwaitConsumedAsync(
                                new AgentTurnEvent.ToolStarted(call.CallId, call.Name, ToolJson.Serialize(call.Arguments)),
                                invocationCt);

                            if (context.Function is UnavailableToolFunction)
                            {
                                var unavailable = new Dictionary<string, object?>
                                {
                                    ["isError"] = true,
                                    ["code"] = "tool_unavailable",
                                    ["tool"] = call.Name,
                                    ["message"] = "This tool is not available in this turn.",
                                };
                                await pump.EmitAndAwaitConsumedAsync(
                                    new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(unavailable)),
                                    invocationCt);
                                if (modelClient.ModelCalls >= plan.MaxModelCalls)
                                {
                                    budgetExhausted = true;
                                    context.Terminate = true;
                                }
                                return unavailable;
                            }

                            currentCall = call.CallId;
                            object? result = null;
                            var serialized = "";
                            ExceptionDispatchInfo? fault = null;
                            var sensitive = SensitiveTelemetry;
                            var toolSpan = AgentTelemetry.Tool(call, sensitive, (context.Function as ContractTool)?.Schema);
                            try
                            {
                                result = await context.Function.InvokeAsync(context.Arguments, invocationCt);
                                invocationCt.ThrowIfCancellationRequested();
                                serialized = ToolJson.Serialize(result);
                                AgentTelemetry.Result(toolSpan, serialized, sensitive);
                            }
                            catch (Exception error)
                            {
                                LogToolInvocationFaulted(_logger, error);
                                AgentTelemetry.Failed(toolSpan, error);
                                fault = ExceptionDispatchInfo.Capture(error);
                            }
                            finally
                            {
                                currentCall = null;
                                toolSpan?.Dispose();
                            }

                            if (fault is not null)
                            {
                                var cancelled = fault.SourceException is OperationCanceledException;
                                if (!cancelled) { fault.SourceException.Data["AgentToolFailed"] = true; }
                                pump.TryEmit(new AgentTurnEvent.ToolFailed(call.CallId, call.Name, cancelled ? "tool_cancelled" : "tool_failed",
                                    cancelled ? "The tool call was interrupted." : fault.SourceException.Message));
                                fault.Throw();
                            }

                            if (string.Equals(context.Function.Name, AgentTools.SearchName, StringComparison.Ordinal))
                            {
                                AgentToolSet.WidenFromNeuronsSearch(result, serialized, routableTools, activeTools, options, context.Options, _logger);
                            }
                            else if (operationProxies is not null
                                && ToolPolicy.TryExtractLaunchedAppId(context.Function.Name, call.Arguments) is { } launchedAppId)
                            {
                                AgentToolSet.WidenOperationsForLaunchedApp(
                                    launchedAppId,
                                    edge,
                                    operationProxies,
                                    plan.Conversation,
                                    routableTools,
                                    allTools,
                                    activeTools,
                                    additionalTools,
                                    options,
                                    context.Options,
                                    _logger);
                            }

                            await pump.EmitAndAwaitConsumedAsync(
                                new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, serialized),
                                invocationCt);
                            if (modelClient.ModelCalls >= plan.MaxModelCalls)
                            {
                                budgetExhausted = true;
                                context.Terminate = true;
                            }
                            return result;
                        };
                    })
                    .Build();

                ChatResponse response;
                if (plan.Streaming)
                {
                    var updates = new List<ChatResponseUpdate>();
                    await foreach (var update in invokingClient.GetStreamingResponseAsync(messages, options, runCt))
                    {
                        updates.Add(update);
                    }
                    response = updates.ToChatResponse();
                }
                else
                {
                    response = await invokingClient.GetResponseAsync(messages, options, runCt);
                }

                runCt.ThrowIfCancellationRequested();
                if (budgetExhausted || response.Messages.LastOrDefault()?.Contents.OfType<FunctionCallContent>().Any() == true)
                {
                    throw new InvalidOperationException("The agent reached its model-call budget.");
                }

                var usage = response.Usage;
                pump.TryEmit(new AgentTurnEvent.Completed(
                    [.. response.Messages.Select(InferenceMapping.FromChatMessage)],
                    usage is null ? null : new(usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount)));
                pump.TryEmit(new AgentTurnEvent.Finished());
            }
            finally
            {
                pump.Complete();
            }
        }

        var runTask = RunInvokingLoopAsync();
        var runTaskAwaited = false;
        TaskCompletionSource? pendingAck = null;
        try
        {
            while (await pump.Reader.WaitToReadAsync(ct))
            {
                while (pump.Reader.TryRead(out var item))
                {
                    pendingAck = item.Ack;
                    yield return item.Event;
                    pendingAck?.TrySetResult();
                    pendingAck = null;
                }
            }

            runTaskAwaited = true;
            await runTask;
        }
        finally
        {
            pendingAck?.TrySetCanceled(CancellationToken.None);
            await pumpCts.CancelAsync();
            if (!runTaskAwaited)
            {
                try
                {
                    await runTask;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception error)
                {
                    LogBackgroundLoopCleanupFailed(_logger, error);
                }
            }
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
            // The deployment's own client: provider-neutral settings pass through, provider
            // settings it cannot honor fail here rather than being dropped.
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
        // A context is a plain neuron (06-05), reached by its os key "{brain}/{key}".
        async Task<IEnumerable<ContextEntry>> Read(string key)
        {
            try
            {
                var snapshot = readContext is not null
                    ? await readContext(key, ct)
                    : await SiloNeurons.Get<IAgentContext>(services, key).Read().WaitAsync(ct);
                return snapshot.Entries;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogContextReadFailed(_logger, error, key);
                return [];
            }
        }
        // The reads overlap; Task.WhenAll keeps the results in the order of keys.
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: agent tool invocation faulted before rethrow")]
    private static partial void LogToolInvocationFaulted(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: agent turn background loop cleanup")]
    private static partial void LogBackgroundLoopCleanupFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading IWebSearch.Provider for native search decision")]
    private static partial void LogWebSearchProviderReadFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Context {Context} could not be read; the turn continues without it.")]
    private static partial void LogContextReadFailed(ILogger logger, Exception error, string context);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Swallowed failure: reading open workspace apps for scoped component operations")]
    private static partial void LogOpenWorkspaceAppsReadFailed(ILogger logger, Exception error);
}
