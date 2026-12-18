using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Idiomatic <see cref="Microsoft.Agents.AI"/> (<c>1.28.0</c>) turn runtime composing <see cref="ChatClientAgent"/>,
/// <see cref="ChatHistoryProvider"/>, <see cref="TieredToolContextProvider"/>, <see cref="CompactionProvider"/>,
/// <see cref="DeviceFailoverChatClient"/>, and <see cref="FunctionInvokingChatClient"/> while preserving
/// IntoChat's pulled <see cref="AgentTurnEvent"/> persistence contract.
/// </summary>
internal static class InoAgentRuntime
{
    public static async IAsyncEnumerable<AgentTurnEvent> ExecuteAsync(
        IChatClient primaryClient,
        ModelCatalog catalog,
        TurnPlan effectivePlan,
        ModelSelection? selection,
        InferenceOptions? settings,
        ResolvedModel initialResolved,
        ModelDescriptor initialDescriptor,
        TurnCompactionBudget initialCompactionBudget,
        ChatOptions initialOptions,
        IReadOnlyList<ChatMessage> historyMessages,
        IReadOnlyList<ChatMessage> knowledgeMessages,
        ChatMessage inputMessage,
        List<AIFunction> routableTools,
        List<AIFunction> allTools,
        List<AITool> activeTools,
        List<AITool> additionalTools,
        IReadOnlyList<string> openApps,
        DigitalBrain.Access.EdgeAuthority? edge,
        DigitalBrain.Neurons.INeuronProxies? operationProxies,
        bool sensitiveTelemetry,
        Activity? turn,
        ILogger logger,
        ILoggerFactory? loggerFactory,
        IChatClient? summarizerClient = null,
        Func<string, CancellationToken, Task>? onCompactionSummary = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateUnbounded<(AgentTurnEvent Event, TaskCompletionSource? Ack)>(
            new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false,
            });

        async Task EmitAndAwaitAckAsync(AgentTurnEvent ev, CancellationToken token)
        {
            var ack = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await channel.Writer.WriteAsync((ev, ack), token).ConfigureAwait(false);
            await ack.Task.WaitAsync(token).ConfigureAwait(false);
        }

        void TryEmit(AgentTurnEvent ev) => channel.Writer.TryWrite((ev, null));

        var seenCallIds = new HashSet<string>(StringComparer.Ordinal);
        var activeResolved = initialResolved;
        var activeDescriptor = initialDescriptor;
        var activeCompactionBudget = initialCompactionBudget;
        var effectivePrimaryClient = activeResolved.Provider is AiProvider.Ollama or AiProvider.LlamaCpp or AiProvider.Device
            && primaryClient is not ToolCallRecoveryChatClient
            ? new ToolCallRecoveryChatClient(primaryClient, logger)
            : primaryClient;

        var failoverClient = new DeviceFailoverChatClient(
            effectivePrimaryClient,
            async (reason, currentOptions, fallbackCt) =>
            {
                if (activeResolved.Provider != AiProvider.Device)
                {
                    throw new IntoChat.OS.Modules.Devices.DeviceUnavailableException(reason);
                }

                activeResolved = await catalog.ResolveCloudFallbackAsync(
                    effectivePlan.ScopeId,
                    ModelRole.Chat,
                    selection,
                    allTools.Count > 0,
                    activeResolved.Model,
                    reason,
                    fallbackCt).ConfigureAwait(false);

                var (rebuilt, descriptor, _) = AgentTurnLoop.BuildTurnOptions(
                    catalog,
                    effectivePlan,
                    selection,
                    settings,
                    activeResolved,
                    activeTools,
                    openApps);
                activeDescriptor = descriptor;
                activeCompactionBudget = TurnCompactionFactory.CalculateBudget(
                    activeResolved,
                    activeDescriptor,
                    rebuilt.Instructions,
                    activeTools,
                    knowledgeMessages);
                CopyChatOptions(rebuilt, currentOptions);
                await EmitAndAwaitAckAsync(new AgentTurnEvent.ModelSelected(activeResolved, descriptor), fallbackCt).ConfigureAwait(false);
                var cloudClient = await catalog.CreateClient(effectivePlan.ScopeId, activeResolved, fallbackCt).ConfigureAwait(false);
                return (cloudClient, currentOptions ?? rebuilt);
            });

        var trackingClient = new TurnStepValidationChatClient(
            failoverClient,
            seenCallIds,
            additionalTools,
            () => activeCompactionBudget,
            summarizerClient,
            onCompactionSummary,
            logger,
            TryEmit,
            turn);

        var resonanceProvider = IntoChat.OS.Modules.AI.Resonance.Application.ResonanceTurnPipeline.CurrentProvider
            ?? new IntoChat.OS.Modules.AI.Resonance.Application.ResonanceContextProvider(effectivePlan.ResonantPlaybookInstructions);
        resonanceProvider.AttachToolSurface(routableTools, activeTools, additionalTools, effectivePlan.RequireApprovalForWrites);

        using var fastPathClient = new IntoChat.OS.Modules.AI.Resonance.Application.SystemOneFastPathChatClient(
            trackingClient,
            resonanceProvider,
            resonanceProvider.TurnContext?.ScopedServices,
            resonanceProvider.TurnContext?.Edge ?? edge,
            resonanceProvider.TurnContext?.CapturedCaller ?? edge?.Current,
            effectivePlan.Conversation,
            effectivePlan.RunId,
            resonanceProvider.TurnContext?.Seated,
            onEventAsync: (ev, evCt) =>
            {
                if (ev is AgentTurnEvent.TextChunk)
                {
                    TryEmit(ev);
                    return Task.CompletedTask;
                }

                return EmitAndAwaitAckAsync(ev, evCt);
            });

        var budgetExhausted = false;
        using var invokingClient = new ChatClientBuilder(fastPathClient)
            .UseFunctionInvocation(loggerFactory, cfg =>
            {
                cfg.MaximumIterationsPerRequest = effectivePlan.MaxModelCalls;
                cfg.MaximumConsecutiveErrorsPerRequest = 0;
                cfg.AllowConcurrentInvocation = false;
                cfg.AdditionalTools = additionalTools;
                cfg.FunctionInvoker = async (context, invocationCt) =>
                {
                    var call = context.CallContent;
                    await EmitAndAwaitAckAsync(
                        new AgentTurnEvent.ToolStarted(call.CallId, call.Name, ToolJson.Serialize(call.Arguments)),
                        invocationCt).ConfigureAwait(false);

                    if (context.Function is UnavailableToolFunction)
                    {
                        var unavailable = new Dictionary<string, object?>
                        {
                            ["isError"] = true,
                            ["code"] = "tool_unavailable",
                            ["tool"] = call.Name,
                            ["message"] = "This tool is not available in this turn.",
                        };
                        await EmitAndAwaitAckAsync(
                            new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(unavailable)),
                            invocationCt).ConfigureAwait(false);
                        if (trackingClient.ModelCalls >= effectivePlan.MaxModelCalls)
                        {
                            budgetExhausted = true;
                            context.Terminate = true;
                        }
                        return unavailable;
                    }

                    object? result = null;
                    var serialized = string.Empty;
                    ExceptionDispatchInfo? fault = null;
                    var toolSpan = AgentTelemetry.Tool(call, sensitiveTelemetry, (context.Function as ContractTool)?.Schema);
                    try
                    {
                        result = await context.Function.InvokeAsync(context.Arguments, invocationCt).ConfigureAwait(false);
                        invocationCt.ThrowIfCancellationRequested();
                        serialized = ToolJson.Serialize(result);
                        AgentTelemetry.Result(toolSpan, serialized, sensitiveTelemetry);
                    }
                    catch (Exception error)
                    {
                        AgentTelemetry.Failed(toolSpan, error);
                        fault = ExceptionDispatchInfo.Capture(error);
                    }
                    finally
                    {
                        toolSpan?.Dispose();
                    }

                    if (fault is not null)
                    {
                        var source = fault.SourceException;
                        var cancelled = source is OperationCanceledException;
                        var recoverable = source is FileNotFoundException
                            or DirectoryNotFoundException
                            or ArgumentException
                            or System.Text.Json.JsonException
                            or InvalidOperationException;
                        var fatal = cancelled
                            || source is UnauthorizedAccessException
                            || source.Message.Contains("stamped caller", StringComparison.OrdinalIgnoreCase)
                            || !recoverable;

                        if (fatal)
                        {
                            if (!cancelled)
                            {
                                source.Data["AgentToolFailed"] = true;
                            }

                            TryEmit(new AgentTurnEvent.ToolFailed(
                                call.CallId,
                                call.Name,
                                cancelled ? "tool_cancelled" : "tool_failed",
                                cancelled ? "The tool call was interrupted." : source.Message));
                            fault.Throw();
                        }

                        var errPayload = new Dictionary<string, object?>
                        {
                            ["isError"] = true,
                            ["code"] = "tool_error",
                            ["tool"] = call.Name,
                            ["message"] = source.Message,
                        };

                        await EmitAndAwaitAckAsync(
                            new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, ToolJson.Serialize(errPayload)),
                            invocationCt).ConfigureAwait(false);

                        if (trackingClient.ModelCalls >= effectivePlan.MaxModelCalls)
                        {
                            budgetExhausted = true;
                            context.Terminate = true;
                        }

                        return errPayload;
                    }

                    if (string.Equals(context.Function.Name, AgentTools.SearchName, StringComparison.Ordinal))
                    {
                        AgentToolSet.WidenFromNeuronsSearch(result, serialized, routableTools, activeTools, initialOptions, context.Options, logger);
                        activeCompactionBudget = TurnCompactionFactory.CalculateBudget(
                            activeResolved,
                            activeDescriptor,
                            context.Options?.Instructions ?? initialOptions.Instructions,
                            activeTools,
                            knowledgeMessages);
                    }
                    else if (operationProxies is not null
                        && ToolPolicy.TryExtractLaunchedAppId(context.Function.Name, call.Arguments) is { } launchedAppId)
                    {
                        AgentToolSet.WidenOperationsForLaunchedApp(
                            launchedAppId,
                            edge,
                            operationProxies,
                            effectivePlan.Conversation,
                            routableTools,
                            allTools,
                            activeTools,
                            additionalTools,
                            initialOptions,
                            context.Options,
                            logger);
                        activeCompactionBudget = TurnCompactionFactory.CalculateBudget(
                            activeResolved,
                            activeDescriptor,
                            context.Options?.Instructions ?? initialOptions.Instructions,
                            activeTools,
                            knowledgeMessages);
                    }
                    else if (string.Equals(context.Function.Name, AgentToolSet.ToolsSearchName, StringComparison.Ordinal)
                        || string.Equals(context.Function.Name, AgentToolSet.ActivateArtCraftStudioName, StringComparison.Ordinal))
                    {
                        activeCompactionBudget = TurnCompactionFactory.CalculateBudget(
                            activeResolved,
                            activeDescriptor,
                            context.Options?.Instructions ?? initialOptions.Instructions,
                            activeTools,
                            knowledgeMessages);
                    }

                    var compactedToolSerialized = TurnCompactionFactory.ClipToolPayloadIfNeeded(
                        serialized,
                        activeCompactionBudget.MaxToolResultChars);
                    var modelToolReturn = ReferenceEquals(compactedToolSerialized, serialized)
                        ? result
                        : compactedToolSerialized;

                    await EmitAndAwaitAckAsync(
                        new AgentTurnEvent.ToolCompleted(call.CallId, call.Name, compactedToolSerialized),
                        invocationCt).ConfigureAwait(false);

                    if (trackingClient.ModelCalls >= effectivePlan.MaxModelCalls)
                    {
                        budgetExhausted = true;
                        context.Terminate = true;
                    }

                    return modelToolReturn;
                };
            })
            .Build();

        var contextProviders = new List<AIContextProvider>(3)
        {
            resonanceProvider,
            new TieredToolContextProvider(activeTools, runtimeInstructions: null, contextMessages: null),
            TurnCompactionFactory.CreateProvider(
                budget: activeCompactionBudget,
                summarizerClient: summarizerClient,
                onSummaryPersisted: onCompactionSummary,
                loggerFactory: loggerFactory),
        };

        var orderedHistory = new List<ChatMessage>(knowledgeMessages.Count + historyMessages.Count);
        orderedHistory.AddRange(knowledgeMessages);
        orderedHistory.AddRange(historyMessages);

        var agentBaseOptions = initialOptions.Clone();
        agentBaseOptions.Tools = null;

        var agent = new ChatClientAgent(
            invokingClient,
            new ChatClientAgentOptions
            {
                Name = effectivePlan.AgentName ?? AgentTurnLoop.AgentName(effectivePlan.Conversation),
                ChatOptions = agentBaseOptions,
                UseProvidedChatClientAsIs = true,
                ChatHistoryProvider = new SliceChatHistoryProvider(orderedHistory),
                AIContextProviders = contextProviders,
            },
            loggerFactory);

        using var runCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var runCt = runCts.Token;

        async Task RunAgentAsync()
        {
            if (turn is not null)
            {
                Activity.Current = turn;
            }

            try
            {
                var session = await agent.CreateSessionAsync(runCt).ConfigureAwait(false);
                ChatClientAgentRunOptions? runOptions = null;

                ChatResponse finalResponse;
                if (effectivePlan.Streaming)
                {
                    var updates = new List<AgentResponseUpdate>();
                    await foreach (var update in agent.RunStreamingAsync([inputMessage], session, runOptions, runCt).ConfigureAwait(false))
                    {
                        updates.Add(update);
                    }
                    finalResponse = updates.Select(static u => u.AsChatResponseUpdate()).ToChatResponse();
                }
                else
                {
                    var agentResponse = await agent.RunAsync([inputMessage], session, runOptions, runCt).ConfigureAwait(false);
                    finalResponse = new ChatResponse([.. agentResponse.Messages])
                    {
                        Usage = agentResponse.Usage,
                    };
                }

                runCt.ThrowIfCancellationRequested();
                if (budgetExhausted || finalResponse.Messages.LastOrDefault()?.Contents.OfType<FunctionCallContent>().Any() == true)
                {
                    throw new InvalidOperationException("The agent reached its model-call budget.");
                }

                var usage = finalResponse.Usage;
                TryEmit(new AgentTurnEvent.Completed(
                    [.. finalResponse.Messages.Select(InferenceMapping.FromChatMessage)],
                    usage is null ? null : new(usage.InputTokenCount, usage.OutputTokenCount, usage.TotalTokenCount))
                {
                    GiReceipt = resonanceProvider.CurrentReceipt,
                });
                TryEmit(new AgentTurnEvent.Finished());
            }
            finally
            {
                channel.Writer.TryComplete();
            }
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
                try
                {
                    await runTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception error)
                {
                    logger.LogDebug(error, "Background ChatClientAgent turn cleanup faulted.");
                }
            }
        }
    }

    private static void CopyChatOptions(ChatOptions source, ChatOptions? target)
    {
        if (target is null)
        {
            return;
        }

        target.ModelId = source.ModelId;
        target.Temperature = source.Temperature;
        target.TopP = source.TopP;
        target.MaxOutputTokens = source.MaxOutputTokens;
        target.Reasoning = source.Reasoning;
        target.ResponseFormat = source.ResponseFormat;
        target.AdditionalProperties = source.AdditionalProperties;
        target.Instructions = source.Instructions;
        target.Tools = source.Tools;
        target.ToolMode = source.ToolMode;
    }

    private sealed class SliceChatHistoryProvider(IReadOnlyList<ChatMessage> history) : ChatHistoryProvider
    {
        protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
            InvokingContext context,
            CancellationToken cancellationToken = default)
            => new(history);
    }

    private sealed class TurnStepValidationChatClient(
        IChatClient inner,
        HashSet<string> seenCallIds,
        List<AITool> additionalTools,
        Func<TurnCompactionBudget> budgetAccessor,
        IChatClient? summarizerClient,
        Func<string, CancellationToken, Task>? onCompactionSummary,
        ILogger logger,
        Action<AgentTurnEvent> emit,
        Activity? turn) : DelegatingChatClient(inner)
    {
        private int _step;
        private bool _firstTokenRecorded;
        private long _modelStart = Stopwatch.GetTimestamp();

        public int ModelCalls => Volatile.Read(ref _step);

        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var step = Interlocked.Increment(ref _step) - 1;
            if (step == 0)
            {
                _modelStart = Stopwatch.GetTimestamp();
            }

            if (options is not null)
            {
                options.Tools ??= [];
                if (options.Tools.Count == 0)
                {
                    options.ToolMode = ChatToolMode.None;
                }
            }

            var effectiveMessages = await CompactIntraTurnIfNeededAsync(step, messages, cancellationToken).ConfigureAwait(false);
            var response = await base.GetResponseAsync(effectiveMessages, options, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response.Messages.Count == 0)
            {
                throw new InvalidOperationException("The provider returned no messages.");
            }

            if (!string.IsNullOrEmpty(response.Text))
            {
                RecordFirstTokenIfNeeded();
                emit(new AgentTurnEvent.TextChunk(response.Text));
            }

            NormalizeAndPrepareCalls(step, response.Messages);
            return response;
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var step = Interlocked.Increment(ref _step) - 1;
            if (step == 0)
            {
                _modelStart = Stopwatch.GetTimestamp();
            }

            if (options is not null)
            {
                options.Tools ??= [];
                if (options.Tools.Count == 0)
                {
                    options.ToolMode = ChatToolMode.None;
                }
            }

            var effectiveMessages = await CompactIntraTurnIfNeededAsync(step, messages, cancellationToken).ConfigureAwait(false);
            var updates = new List<ChatResponseUpdate>();
            await foreach (var update in base.GetStreamingResponseAsync(effectiveMessages, options, cancellationToken).ConfigureAwait(false))
            {
                updates.Add(update);
                if (!string.IsNullOrEmpty(update.Text))
                {
                    RecordFirstTokenIfNeeded();
                    emit(new AgentTurnEvent.TextChunk(update.Text));
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = updates.ToChatResponse();
            if (snapshot.Messages.Count == 0)
            {
                throw new InvalidOperationException("The provider returned no messages.");
            }

            NormalizeAndPrepareCalls(step, snapshot.Messages);
            foreach (var normalizedUpdate in snapshot.ToChatResponseUpdates())
            {
                yield return normalizedUpdate;
            }
        }

        private async Task<IEnumerable<ChatMessage>> CompactIntraTurnIfNeededAsync(
            int step,
            IEnumerable<ChatMessage> messages,
            CancellationToken ct)
        {
            if (step <= 0)
            {
                return messages;
            }

            var budget = budgetAccessor();
            var list = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
            return await TurnCompactionFactory.CompactMessagesAsync(
                list,
                summarizerClient: summarizerClient,
                summarizeThresholdTokens: budget.SummarizeThresholdTokens,
                summarizeMessageThreshold: budget.SummarizeMessageThreshold,
                maxContextWindowTokens: budget.AvailableHistoryWindowTokens,
                maxOutputTokens: budget.MaxOutputTokens,
                preserveToolResultGroups: budget.PreserveToolResultGroups,
                onSummaryPersisted: onCompactionSummary,
                logger: logger,
                ct: ct).ConfigureAwait(false);
        }

        private void RecordFirstTokenIfNeeded()
        {
            if (!_firstTokenRecorded)
            {
                _firstTokenRecorded = true;
                AgentTelemetry.FirstToken(turn ?? Activity.Current, Stopwatch.GetElapsedTime(_modelStart));
            }
        }

        /// <summary>
        /// Normalizes provider-emitted tool call identities before <see cref="FunctionInvokingChatClient"/> consumes them.
        /// OpenAI-compatible streaming providers (notably OpenRouter DeepSeek emitting parallel or consecutive tool-call
        /// chunks) sometimes omit <see cref="FunctionCallContent.CallId"/> or reuse a flat chunk index such as
        /// <c>"call_0"</c> across separate model steps inside one turn. A live turn must never die over a provider's
        /// missing/reused streaming tool ID: we deterministically synthesize a unique normalized identity, rewrite it
        /// in place on the message <see cref="ChatMessage.Contents"/> so invocation emits match the
        /// <c>ToolStarted</c>/<c>ToolCompleted</c> events, and register an unavailable-tool placeholder when the name is
        /// not offered, so the model can self-correct on the next step.
        /// </summary>
        private void NormalizeAndPrepareCalls(int step, IList<ChatMessage> messages)
        {
            for (var m = 0; m < messages.Count; m++)
            {
                var message = messages[m];
                for (var i = 0; i < message.Contents.Count; i++)
                {
                    if (message.Contents[i] is not FunctionCallContent call)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(call.CallId) || !seenCallIds.Add(call.CallId))
                    {
                        var freshId = $"call_{step}_{i}_{Guid.NewGuid().ToString("N")[..8]}";
                        seenCallIds.Add(freshId);
                        call = new FunctionCallContent(freshId, call.Name, call.Arguments);
                        message.Contents[i] = call;
                    }

                    if (!additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, call.Name, StringComparison.Ordinal)))
                    {
                        additionalTools.Add(new UnavailableToolFunction(call.Name));
                    }
                }
            }
        }
    }

    internal sealed class UnavailableToolFunction(string name) : AIFunction
    {
        public override string Name => name;
        public override string Description => "Placeholder for an unavailable tool call.";

        protected override ValueTask<object?> InvokeCoreAsync(AIFunctionArguments arguments, CancellationToken cancellationToken)
            => ValueTask.FromResult<object?>(null);
    }
}
