using IntoChat.Software.Assistant.Contracts;
using System.ClientModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Anthropic.Exceptions;
using IntoChat.Telemetry;
using IntoChat.Sdk.Memory;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Compute;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Software.Assistant.Internal.Sessions;
using IntoChat.Software.Assistant.Internal.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace IntoChat.Software.Assistant.Internal;

internal sealed partial class TurnPipeline(
    IProviderChatClientFactory clientFactory,
    CompositeEmbeddingGenerator embedder,
    IOptions<AssistantOptions> options,
    TimeProvider clock,
    IEnumerable<ISoftwareToolContributor>? toolContributors = null,
    IGrainSignalSink? signalSink = null,
    ISoftwareMcpToolProvider? mcpToolProvider = null,
    ILocalFolderLeaseBroker? leaseBroker = null,
    INeuronProxies? neuronProxies = null,
    IComputeQuotaTracker? quotaTracker = null,
    ILogger<TurnPipeline>? logger = null)
{
    private const int MaxSessionMessages = 40;
    private const int MaxDetachedSessions = 256;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;
    private readonly ConcurrentDictionary<string, string> _detachedSessions = new(StringComparer.Ordinal);
    private OrleansChatHistoryProvider? _historyProvider;

    private OrleansChatHistoryProvider HistoryProvider
        => _historyProvider ??= new OrleansChatHistoryProvider(MaxSessionMessages, SaveSessionJsonAsync, _logger);

    public async Task<AiAskResult> ExecuteTurnAsync(
        BrainId brain,
        Func<IDecisionGate> getDecisionGate,
        Func<IMemory> getMemory,
        AgentTurnRequested req,
        ChatTurnMessage[] history,
        IAgentTurnSink? sink,
        Action<string>? onReplyStarted = null,
        Func<IModelRegistry>? getModels = null,
        CancellationToken ct = default,
        Func<ChatResponseUpdate, CancellationToken, ValueTask>? onResponseUpdate = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var startTs = Stopwatch.GetTimestamp();
        string? replyId = null;
        if (sink is not null)
        {
            replyId = await sink.BeginReplyAsync(req.AgentHandle, req.UserEntryId, ct);
            onReplyStarted?.Invoke(replyId);
        }

        ComputeQuotaNotice? capturedQuota = null;
        using var quotaScope = quotaTracker?.BeginTurnCapture(notice => Volatile.Write(ref capturedQuota, notice));
        try
        {
            // 1. System-1 Fast-Path & Policy Gate via IDecisionGate (<1ms, 0 LLM tokens)
            if (options.Value.EnableSystemOneFastPath)
            {
                var gate = getDecisionGate();
                var receipt = await gate.EvaluateTurnAsync(req.ConversationId, req.AgentHandle, req.Prompt, ct);
                if (!receipt.Allowed)
                {
                    var blockedReason = string.IsNullOrWhiteSpace(receipt.Reason) ? "skill_inhibited" : receipt.Reason;
                    if (sink is not null && replyId is not null)
                    {
                        await sink.FailReplyAsync(replyId, $"Turn inhibited by policy ({blockedReason}).", ct);
                    }

                    return new AiAskResult(string.Empty, Error: blockedReason);
                }

                if (!string.IsNullOrWhiteSpace(receipt.Reason)
                    && receipt.Reason.StartsWith("fastpath:", StringComparison.OrdinalIgnoreCase))
                {
                    var fastAnswer = receipt.Reason["fastpath:".Length..].Trim();
                    if (fastAnswer.Length > 0)
                    {
                        if (sink is not null && replyId is not null)
                        {
                            await sink.StreamEventAsync(
                                new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, fastAnswer, ModelId: "system1/venn"),
                                ct);
                            await sink.CompleteReplyAsync(replyId, modelId: "system1/venn", ct: ct);
                        }

                        return new AiAskResult(fastAnswer, ModelId: "system1/venn");
                    }
                }
            }

            // 2. Resolve provider client & build HarnessAgent with BrainMemoryContextProvider
            ProviderRouterSnapshotDto? routerSnapshot = null;
            var requestedModel = req.ExplicitModel;
            if (getModels is not null)
            {
                try
                {
                    routerSnapshot = await getModels().ReadRouterAsync(ct);
                    if (requestedModel is null
                        && !string.IsNullOrWhiteSpace(routerSnapshot.SelectedModelId)
                        && !string.Equals(routerSnapshot.SelectedModelId, "auto", StringComparison.OrdinalIgnoreCase))
                    {
                        requestedModel = new ModelId(routerSnapshot.SelectedModelId);
                    }
                }
                catch (InvalidOperationException ex)
                {
                    LogRouterReadFailed(_logger, ex);
                }
            }

            var (rawClient, modelId) = await clientFactory.CreateAsync(brain, req.Role, requestedModel, routerSnapshot, ct);
            IntoChatTelemetry.AiRouterSelectedProvider.Add(1, new KeyValuePair<string, object?>("model", modelId));
            var liveBrainProvider = new LiveBrainContextProvider(neuronProxies, brain, req.AgentHandle, routerSnapshot);
            _ = await liveBrainProvider.ResolveDefinitionAsync(ct);

            var contextProviders = new List<AIContextProvider>
            {
                liveBrainProvider,
                new MemoryContextProvider(getMemory, req, options.Value.MaxWokenZettels, neuronProxies, brain),
                new CapabilityRoutingContextProvider(
                    embedder,
                    brain,
                    req.Authority,
                    signalSink,
                    toolContributors ?? [],
                    req.ReplySink,
                    mcpToolProvider,
                    leaseBroker,
                    options.Value.GetEffectiveEnterprisePolicy(),
                    turnPrompt: req.Prompt,
                    neuronProxies: neuronProxies),
            };

            var persistSession = !string.IsNullOrWhiteSpace(req.ConversationId)
                && !string.Equals(req.ConversationId, "direct", StringComparison.OrdinalIgnoreCase);
            var sessionKey = persistSession ? $"{req.AgentHandle}:{req.ConversationId}" : null;

            var baseAgent = new ChatClientAgent(rawClient, new ChatClientAgentOptions
            {
                Name = liveBrainProvider.ResolvedAssistantName,
                PersistPartialMessagesOnCancellation = true,
                RequirePerServiceCallChatHistoryPersistence = true,
                ClearOnChatHistoryProviderConflict = true,
                ChatHistoryProvider = HistoryProvider,
                ChatOptions = new ChatOptions
                {
                    Instructions = string.IsNullOrWhiteSpace(req.SystemDirective) ? null : req.SystemDirective.Trim(),
                    MaxOutputTokens = options.Value.MaxOutputTokens,
                },
                AIContextProviders = contextProviders,
            });
            AIAgent agent = new ToolApprovalAgent(baseAgent, new ToolApprovalAgentOptions
            {
                MaxAutoApprovalIterations = 10,
            });

            var incomingHistoryFingerprint = ComputeHistoryFingerprint(history, req.Prompt);
            var session = await LoadOrCreateSessionAsync(agent, brain, sessionKey, incomingHistoryFingerprint, ct);
            if (sessionKey is not null)
            {
                OrleansChatHistoryProvider.BindSessionTarget(session, brain, sessionKey, incomingHistoryFingerprint);
            }

            var hasPersistedHistory = session.TryGetInMemoryChatHistory(out var existingHistory)
                && existingHistory is { Count: > 0 };

            var messages = new List<ChatMessage>();
            if (hasPersistedHistory)
            {
                var userContents = await BuildUserContentsAsync(req.Prompt, req.AttachmentPaths, ct);
                messages.Add(new ChatMessage(ChatRole.User, userContents));
            }
            else
            {
                foreach (var h in history)
                {
                    if (string.IsNullOrWhiteSpace(h.Text))
                    {
                        continue;
                    }

                    var role = string.Equals(h.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                        ? ChatRole.Assistant
                        : ChatRole.User;
                    messages.Add(new ChatMessage(role, h.Text));
                }

                if (messages.Count == 0 || !string.Equals(messages[^1].Text, req.Prompt, StringComparison.Ordinal))
                {
                    var userContents = await BuildUserContentsAsync(req.Prompt, req.AttachmentPaths, ct);
                    messages.Add(new ChatMessage(ChatRole.User, userContents));
                }
                else if (req.AttachmentPaths is { Length: > 0 })
                {
                    var userContents = await BuildUserContentsAsync(req.Prompt, req.AttachmentPaths, ct);
                    messages[^1] = new ChatMessage(ChatRole.User, userContents);
                }
            }

            var buffer = new StringBuilder();
            var cards = new List<UiCardPayload>();
            var callNames = new Dictionary<string, string>(StringComparer.Ordinal);

            await foreach (var update in agent.RunStreamingAsync(messages, session, cancellationToken: ct))
            {
                if (onResponseUpdate is not null && update.Contents.Count > 0)
                {
                    await onResponseUpdate(
                        new ChatResponseUpdate(update.Role ?? ChatRole.Assistant, [.. update.Contents]) { ModelId = modelId },
                        ct);
                }

                foreach (var content in update.Contents)
                {
                    switch (content)
                    {
                        case TextReasoningContent reasoning when !string.IsNullOrEmpty(reasoning.Text):
                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(replyId, AgentTurnEventKind.ThinkingDelta, reasoning.Text, ModelId: modelId),
                                    ct);
                            }

                            break;

                        case ToolApprovalRequestContent approvalReq:
                            if (sink is not null && replyId is not null)
                            {
                                var fnCall = approvalReq.ToolCall as FunctionCallContent;
                                var argsJson = fnCall?.Arguments is { Count: > 0 }
                                    ? SerializeArgs(fnCall.Arguments)
                                    : "{}";
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.ToolApprovalRequested,
                                        Text: approvalReq.RequestId,
                                        CallId: fnCall?.CallId ?? approvalReq.RequestId,
                                        ToolName: fnCall?.Name ?? "tool",
                                        ArgumentsJson: argsJson,
                                        ModelId: modelId),
                                    ct);
                            }

                            break;

                        case FunctionCallContent call:
                            callNames[call.CallId] = call.Name;
                            if (sink is not null && replyId is not null)
                            {
                                var argsJson = call.Arguments is { Count: > 0 }
                                    ? SerializeArgs(call.Arguments)
                                    : "{}";
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.ToolCallStarted,
                                        CallId: call.CallId,
                                        ToolName: call.Name,
                                        ArgumentsJson: argsJson,
                                        ModelId: modelId),
                                    ct);
                            }

                            break;

                        case FunctionResultContent result:
                            var preview = result.Exception?.Message ?? result.Result?.ToString() ?? string.Empty;
                            var toolName = callNames.TryGetValue(result.CallId, out var tn) ? tn : "tool";

                            TryAppendWorkbookCard(preview, cards);

                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(
                                        replyId,
                                        AgentTurnEventKind.ToolCallCompleted,
                                        Text: preview,
                                        CallId: result.CallId,
                                        ToolName: toolName,
                                        Succeeded: result.Exception is null,
                                        ModelId: modelId),
                                    ct);
                            }

                            break;

                        case TextContent text when !string.IsNullOrEmpty(text.Text):
                            buffer.Append(text.Text);
                            if (sink is not null && replyId is not null)
                            {
                                await sink.StreamEventAsync(
                                    new AgentTurnStreamEvent(replyId, AgentTurnEventKind.TextDelta, text.Text, ModelId: modelId),
                                    ct);
                            }

                            break;
                    }
                }
            }

            var fullText = buffer.ToString();
            if (sink is not null && replyId is not null)
            {
                await sink.CompleteReplyAsync(
                    replyId,
                    cards: cards.Count > 0 ? [.. cards] : null,
                    modelId: modelId,
                    ct: ct);
            }

            var elapsedMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
            IntoChatTelemetry.AiTurnDurationMs.Record(elapsedMs, new KeyValuePair<string, object?>("model", modelId));
            return new AiAskResult(fullText, ModelId: modelId, Cards: cards.Count > 0 ? [.. cards] : null);
        }
        catch (NoProviderConfiguredException ex)
        {
            if (sink is not null && replyId is not null)
            {
                await sink.FailReplyAsync(replyId, ClassifyFailure(ex), ct);
            }

            return new AiAskResult(string.Empty, Error: AgentTurnErrorCodes.NoProviderConfigured);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && TryExtractQuotaNotice(ex, out var quotaNotice))
        {
            quotaTracker?.RecordNotice(brain, quotaNotice!);
            if (sink is not null && replyId is not null)
            {
                await sink.StreamEventAsync(
                    new AgentTurnStreamEvent(replyId, AgentTurnEventKind.QuotaUpdated, Quota: quotaNotice),
                    ct);
                var failure = new AgentTurnFailure(
                    Code: AgentTurnErrorCodes.ProviderBillingLimit,
                    UserMessage: ComputeQuotaParser.FormatUserMessage(quotaNotice!),
                    TechnicalDetail: string.IsNullOrWhiteSpace(ex.Message)
                        ? ComputeQuotaParser.SerializeMarker(quotaNotice!)
                        : ex.Message);
                await sink.FailReplyAsync(replyId, failure, ct);
            }

            return new AiAskResult(string.Empty, Error: quotaNotice!.ErrorCode ?? "quota_exceeded");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            if (sink is not null && replyId is not null)
            {
                await sink.FailReplyAsync(replyId, ClassifyFailure(ex), ct);
            }

            throw;
        }
    }

    internal static AgentTurnFailure ClassifyFailure(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var detail = string.IsNullOrWhiteSpace(ex.Message) ? ex.GetType().Name : ex.Message;

        if (ContainsException<NoProviderConfiguredException>(ex))
        {
            return new AgentTurnFailure(
                Code: AgentTurnErrorCodes.NoProviderConfigured,
                UserMessage: "No AI model provider is configured yet. Open Settings to connect an API key or select a local model.",
                TechnicalDetail: detail);
        }

        if (ContainsException<ComputeQuotaExceededException>(ex))
        {
            return new AgentTurnFailure(
                Code: AgentTurnErrorCodes.ProviderBillingLimit,
                UserMessage: "Your AI provider billing or usage limit has been reached. Open Settings to check billing or switch models.",
                TechnicalDetail: detail);
        }

        if (TryGetHttpStatusCode(ex, out var statusCode))
        {
            if (statusCode is 401 or 403)
            {
                return new AgentTurnFailure(
                    Code: AgentTurnErrorCodes.ProviderAuthFailed,
                    UserMessage: "Your AI provider rejected the configured API key or permissions. Open Settings to update your credentials or switch models.",
                    TechnicalDetail: detail);
            }

            if (statusCode == 402)
            {
                return new AgentTurnFailure(
                    Code: AgentTurnErrorCodes.ProviderBillingLimit,
                    UserMessage: "Your AI provider reported a billing or credit limit. Open Settings to check your provider account or switch models.",
                    TechnicalDetail: detail);
            }

            if (statusCode == 429)
            {
                return new AgentTurnFailure(
                    Code: AgentTurnErrorCodes.ProviderRateLimited,
                    UserMessage: "The AI provider is rate-limiting requests right now. Retry in a moment or switch to another model.",
                    TechnicalDetail: detail);
            }

            if (statusCode is >= 500 and <= 599)
            {
                return new AgentTurnFailure(
                    Code: AgentTurnErrorCodes.ProviderUnavailable,
                    UserMessage: "The AI provider is temporarily unavailable. Retry in a moment or switch to another model.",
                    TechnicalDetail: detail);
            }
        }

        if (ContainsException<TimeoutException>(ex)
            || ContainsException<TimeoutRejectedException>(ex)
            || ContainsException<TaskCanceledException>(ex))
        {
            return new AgentTurnFailure(
                Code: AgentTurnErrorCodes.TurnTimedOut,
                UserMessage: "The response timed out before finishing. Check whether it completed, retry, or switch models.",
                TechnicalDetail: detail);
        }

        if (ContainsException<HttpRequestException>(ex)
            || ContainsException<SocketException>(ex)
            || ContainsException<BrokenCircuitException>(ex))
        {
            return new AgentTurnFailure(
                Code: AgentTurnErrorCodes.ProviderUnavailable,
                UserMessage: "Could not reach the AI provider. Check your connection, retry, or switch to another model.",
                TechnicalDetail: detail);
        }

        return new AgentTurnFailure(
            Code: AgentTurnErrorCodes.UnknownError,
            UserMessage: "Couldn't complete the reply due to an unexpected error. Retry or switch to another model.",
            TechnicalDetail: detail);
    }

    private static bool ContainsException<TException>(Exception root) where TException : Exception
    {
        for (var cur = root; cur is not null; cur = cur.InnerException)
        {
            if (cur is TException)
            {
                return true;
            }

            if (cur is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                {
                    if (ContainsException<TException>(inner))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static bool TryGetHttpStatusCode(Exception root, out int statusCode)
    {
        for (var cur = root; cur is not null; cur = cur.InnerException)
        {
            switch (cur)
            {
                case ClientResultException clientEx when clientEx.Status > 0:
                    statusCode = clientEx.Status;
                    return true;
                case AnthropicApiException anthropicEx when (int)anthropicEx.StatusCode > 0:
                    statusCode = (int)anthropicEx.StatusCode;
                    return true;
                case HttpRequestException httpEx when httpEx.StatusCode is { } code:
                    statusCode = (int)code;
                    return true;
                case AggregateException agg:
                    foreach (var inner in agg.InnerExceptions)
                    {
                        if (TryGetHttpStatusCode(inner, out statusCode))
                        {
                            return true;
                        }
                    }

                    break;
            }
        }

        statusCode = 0;
        return false;
    }

    internal static bool TryExtractQuotaNotice(Exception ex, out ComputeQuotaNotice? notice)
    {
        if (ComputeQuotaParser.TryFromException(ex, out notice))
        {
            return true;
        }

        for (var cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is ClientResultException clientEx && clientEx.Status == (int)HttpStatusCode.PaymentRequired)
            {
                var body = clientEx.GetRawResponse()?.Content?.ToString();
                if (ComputeQuotaParser.TryParseErrorPayload(clientEx.Status, body, null, out notice))
                {
                    return true;
                }

                notice = new ComputeQuotaNotice(
                    ComputeQuotaSeverity.HardStop,
                    ComputeQuotaSource.CloudAllowance,
                    1.0d,
                    Fallback: "byo_key",
                    ErrorCode: "quota_exceeded");
                return true;
            }
        }

        notice = null;
        return false;
    }

    public Task<AiAskResult> AskDirectAsync(
        BrainId brain,
        Func<IDecisionGate> getDecisionGate,
        Func<IMemory> getMemory,
        string systemPrompt,
        string userPrompt,
        ModelRole role,
        ModelId? explicitModel,
        CancellationToken ct)
    {
        var prompt = string.IsNullOrWhiteSpace(systemPrompt)
            ? userPrompt
            : $"{systemPrompt}\n\n{userPrompt}";

        var req = new AgentTurnRequested(
            ConversationId: "direct",
            UserEntryId: Guid.NewGuid().ToString("N"),
            AgentHandle: ChatDefaults.DefaultAgentId,
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            Role: role,
            ExplicitModel: explicitModel);

        return ExecuteTurnAsync(brain, getDecisionGate, getMemory, req, [], sink: null, ct: ct);
    }

    private async Task<AgentSession> LoadOrCreateSessionAsync(
        AIAgent agent,
        BrainId brain,
        string? sessionKey,
        string incomingHistoryFingerprint,
        CancellationToken ct)
    {
        if (sessionKey is null)
        {
            return await agent.CreateSessionAsync(ct);
        }

        string? savedJson = null;
        if (neuronProxies is not null)
        {
            try
            {
                var sessionGrain = neuronProxies.Get<IAgentThreadSession>(
                    new NeuronId(brain, IAgentThreadSession.TypeName, sessionKey));
                savedJson = await sessionGrain.ReadSessionJsonAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogSessionReadFailed(_logger, sessionKey, ex);
            }
        }
        else
        {
            _ = _detachedSessions.TryGetValue($"{brain.Value}:{sessionKey}", out savedJson);
        }

        if (!string.IsNullOrWhiteSpace(savedJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(savedJson);
                var restored = await agent.DeserializeSessionAsync(doc.RootElement, cancellationToken: ct);
                if (OrleansChatHistoryProvider.TryGetHistoryFingerprint(restored, out var savedHash)
                    && !string.IsNullOrEmpty(savedHash)
                    && !string.Equals(savedHash, incomingHistoryFingerprint, StringComparison.Ordinal))
                {
                    return await agent.CreateSessionAsync(ct);
                }

                return restored;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
            {
                LogSessionReadFailed(_logger, sessionKey, ex);
            }
        }

        return await agent.CreateSessionAsync(ct);
    }

    internal const string EmptyHistoryFingerprint = "empty";

    internal static string ComputeHistoryFingerprint(ChatTurnMessage[] history, string currentPrompt)
    {
        if (history.Length == 0)
        {
            return EmptyHistoryFingerprint;
        }

        var count = history.Length;
        if (string.Equals(history[count - 1].Text, currentPrompt, StringComparison.Ordinal))
        {
            count--;
        }

        if (count <= 0)
        {
            return EmptyHistoryFingerprint;
        }

        var sb = new StringBuilder(count * 32);
        for (var i = 0; i < count; i++)
        {
            if (string.IsNullOrWhiteSpace(history[i].Text))
            {
                continue;
            }

            sb.Append(history[i].Role).Append('\0').Append(history[i].Text).Append('\n');
        }

        if (sb.Length == 0)
        {
            return EmptyHistoryFingerprint;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexStringLower(hash);
    }

    private async Task SaveSessionJsonAsync(
        BrainId brain,
        string sessionKey,
        string json,
        CancellationToken ct)
    {
        try
        {
            if (neuronProxies is not null)
            {
                var sessionGrain = neuronProxies.Get<IAgentThreadSession>(
                    new NeuronId(brain, IAgentThreadSession.TypeName, sessionKey));
                await sessionGrain.SaveSessionJsonAsync(json, ct);
            }
            else
            {
                if (_detachedSessions.Count >= MaxDetachedSessions)
                {
                    _detachedSessions.Clear();
                }

                _detachedSessions[$"{brain.Value}:{sessionKey}"] = json;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogSessionPersistFailed(_logger, sessionKey, ex);
        }
    }

    public async Task<string?> GenerateTitleAsync(
        BrainId brain,
        string userPrompt,
        string assistantReply,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(userPrompt))
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            ProviderRouterSnapshotDto? routerSnapshot = null;
            if (neuronProxies is not null)
            {
                try
                {
                    routerSnapshot = await neuronProxies
                        .Get<IModelRegistry>(new NeuronId(brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                        .ReadRouterAsync(timeoutCts.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogRouterReadFailed(_logger, ex);
                }
            }

            var (client, _) = await clientFactory.CreateAsync(brain, ModelRole.Light, explicitModel: null, routerSnapshot, timeoutCts.Token);
            var snippet = assistantReply.Length > 240 ? assistantReply[..240] : assistantReply;
            var msgs = new List<ChatMessage>
            {
                new(ChatRole.System, "Generate a concise 3-to-5 word title for this conversation. Return ONLY the title, no quotes or trailing punctuation."),
                new(ChatRole.User, $"User: {userPrompt}\nAssistant: {snippet}"),
            };
            var response = await client.GetResponseAsync(msgs, new ChatOptions { MaxOutputTokens = 24, Temperature = 0.2f }, timeoutCts.Token);
            var raw = (response.Text ?? string.Empty).Trim().Trim('"', '\'', '.', '!', '?');
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            return raw.Length <= 52 ? raw : raw[..52].TrimEnd();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static async Task<List<AIContent>> BuildUserContentsAsync(
        string prompt,
        string[]? attachmentPaths,
        CancellationToken ct)
    {
        var contents = new List<AIContent> { new TextContent(prompt) };
        if (attachmentPaths is null || attachmentPaths.Length == 0)
        {
            return contents;
        }

        const long maxBinaryBytes = 8 * 1024 * 1024;
        const long maxInlineTextBytes = 32 * 1024;

        foreach (var rawPath in attachmentPaths)
        {
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                continue;
            }

            var path = rawPath.Trim();
            var fileName = Path.GetFileName(path);
            var assoc = FileAssociationCatalog.Resolve(fileName);
            var ext = Path.GetExtension(path).ToLowerInvariant();

            if (!File.Exists(path))
            {
                contents.Add(new TextContent($"[Attached file reference: {fileName} at {path} (associated app: {assoc.AppId})]"));
                continue;
            }

            var info = new FileInfo(path);
            var binaryMime = ext switch
            {
                ".png" => "image/png",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".pdf" => "application/pdf",
                _ => null,
            };

            if (binaryMime is not null && info.Length <= maxBinaryBytes)
            {
                var bytes = await File.ReadAllBytesAsync(path, ct);
                contents.Add(new DataContent(bytes, binaryMime));
                continue;
            }

            var isText = ext is ".txt" or ".md" or ".csv" or ".json" or ".xml" or ".yaml" or ".yml" or ".cs" or ".dart" or ".ts" or ".js" or ".py" or ".sql";
            if (isText && info.Length <= maxInlineTextBytes)
            {
                var text = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
                contents.Add(new TextContent($"[Attached file: {fileName} ({path})]\n{text}"));
                continue;
            }

            contents.Add(new TextContent(
                $"[Attached file: {fileName} at {path} ({info.Length} bytes) — associated IntoChat app: {assoc.AppId}. Use window_open or gridcraft_open_and_recalculate_xlsx to open or inspect it.]"));
        }

        return contents;
    }

    private static void TryAppendWorkbookCard(string preview, List<UiCardPayload> cards)
    {
        if (string.IsNullOrWhiteSpace(preview) || !preview.TrimStart().StartsWith('{'))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(preview);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("kind", out var kindProp)
                && (string.Equals(kindProp.GetString(), "gridcraft_workbook", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(kindProp.GetString(), "window_open", StringComparison.OrdinalIgnoreCase)))
            {
                var fileName = root.TryGetProperty("fileName", out var fn) ? fn.GetString() : null;
                var appId = root.TryGetProperty("appId", out var ap) ? ap.GetString() : null;
                var title = !string.IsNullOrWhiteSpace(fileName)
                    ? $"@{fileName}"
                    : !string.IsNullOrWhiteSpace(appId)
                        ? $"Open {appId}"
                        : "Workbook";
                cards.Add(new UiCardPayload("hyperlink", title, preview));
            }
        }
        catch (JsonException)
        {
        }
    }

    private static string SerializeArgs(IDictionary<string, object?> args)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            foreach (var (k, v) in args)
            {
                writer.WritePropertyName(k);
                WriteArgValue(writer, v);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WriteArgValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null:
                writer.WriteNullValue();
                break;
            case JsonElement el:
                el.WriteTo(writer);
                break;
            case string s:
                writer.WriteStringValue(s);
                break;
            case bool b:
                writer.WriteBooleanValue(b);
                break;
            case int i:
                writer.WriteNumberValue(i);
                break;
            case long l:
                writer.WriteNumberValue(l);
                break;
            case double d:
                writer.WriteNumberValue(d);
                break;
            case IEnumerable<string> strings:
                writer.WriteStartArray();
                foreach (var item in strings)
                {
                    writer.WriteStringValue(item);
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteStringValue(value.ToString() ?? string.Empty);
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read ModelRegistry router snapshot; falling back to default candidate order.")]
    private static partial void LogRouterReadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read persisted AgentThreadSession '{SessionKey}'.")]
    private static partial void LogSessionReadFailed(ILogger logger, string sessionKey, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to persist AgentThreadSession '{SessionKey}'.")]
    private static partial void LogSessionPersistFailed(ILogger logger, string sessionKey, Exception exception);
}
