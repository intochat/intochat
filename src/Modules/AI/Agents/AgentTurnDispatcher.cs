using System.Text;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed record TurnDispatchResult(
    string? SingleTool,
    string? ActualModelId,
    string? FailureError,
    GiTurnReceipt? GiReceipt,
    bool CancelledByStop);

internal sealed class AgentTurnDispatcher(
    IBrain brain,
    INeuronContext context,
    IModelInference? inference,
    ILogger logger,
    ILoggerFactory? loggerFactory)
{
    public async Task<TurnDispatchResult> DispatchAsync(
        AgentTurnRequest request,
        string conversationKey,
        IConversation conversation,
        string handle,
        TurnSlice slice,
        AgentDefinition? seated,
        ModelSelection? resolvedModel,
        ModelWindow window,
        string? windowSummary,
        AiMessage inputMessage,
        string instructions,
        int maxSteps,
        string? turnWorkId,
        bool isSharedRoom,
        ResonanceContextProvider provider,
        IServiceProvider? scoped,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        string? actualModelId,
        TurnPlan? prebuiltPlan,
        CancellationToken turnCt)
    {
        _ = request;
        _ = maxSteps;
        _ = isSharedRoom;
        var hasCatalog = scoped?.GetService<ModelCatalog>() is not null;
        var canRunRunner = hasCatalog && (scoped?.GetService<IChatClient>() is not null
            || (inference ?? scoped?.GetService<IModelInference>()) is not null
            || scoped?.GetService<IAiCredentials>() is not null);
        if (!canRunRunner)
        {
            return await RunFallbackLlmAgentAsync(
                handle, resolvedModel, instructions, window.Messages, windowSummary, inputMessage,
                conversation, slice.Reply.ReplyId, seated, scoped, edge, capturedCaller, conversationKey, provider, actualModelId, turnCt).ConfigureAwait(false);
        }

        return await RunRunnerLoopAsync(prebuiltPlan!, scoped!, conversation, slice.Reply.ReplyId, turnWorkId, edge, capturedCaller, provider, actualModelId, turnCt).ConfigureAwait(false);
    }

    private async Task<TurnDispatchResult> RunRunnerLoopAsync(
        TurnPlan plan, IServiceProvider scoped, IConversation conversation, string replyId, string? turnWorkId,
        EdgeAuthority? edge, Caller? capturedCaller, ResonanceContextProvider provider, string? actualModelId, CancellationToken turnCt)
    {
        var runner = new AgentTurnRunner(scoped, logger: loggerFactory?.CreateLogger<AgentTurnRunner>(), loggerFactory: loggerFactory);
        var completedTools = new List<string>();
        var deltaBuffer = new StringBuilder();
        string? failureError = null;
        GiTurnReceipt? giReceipt = null;
        var cancelledByStop = false;

        await using var enumerator = runner.Run(plan, provider, turnCt).GetAsyncEnumerator(turnCt);
        while (await MoveNextScopedAsync(enumerator, edge, capturedCaller).ConfigureAwait(false))
        {
            (actualModelId, failureError, giReceipt, cancelledByStop) = await HandleRunnerEventAsync(
                enumerator.Current, conversation, replyId, turnWorkId, deltaBuffer, completedTools,
                actualModelId, failureError, giReceipt, cancelledByStop, turnCt).ConfigureAwait(false);
        }

        await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false);
        giReceipt ??= provider.CurrentReceipt;
        if (giReceipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(provider.FastPathModelId))
        {
            actualModelId = provider.FastPathModelId;
        }

        return new TurnDispatchResult(completedTools.Count == 1 ? completedTools[0] : null, actualModelId, failureError, giReceipt, cancelledByStop);
    }

    private static async Task<bool> MoveNextScopedAsync(IAsyncEnumerator<AgentTurnEvent> enumerator, EdgeAuthority? edge, Caller? capturedCaller)
    {
        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
        {
            return await enumerator.MoveNextAsync().ConfigureAwait(false);
        }
    }

    private static async Task FlushDeltaAsync(IConversation conversation, string replyId, StringBuilder deltaBuffer, CancellationToken turnCt)
    {
        if (deltaBuffer.Length == 0)
        {
            return;
        }

        var batch = deltaBuffer.ToString();
        deltaBuffer.Clear();
        await conversation.StreamDelta(replyId, batch, turnCt).ConfigureAwait(false);
    }

    private async Task<(string? ActualModelId, string? FailureError, GiTurnReceipt? GiReceipt, bool CancelledByStop)> HandleRunnerEventAsync(
        AgentTurnEvent ev, IConversation conversation, string replyId, string? turnWorkId, StringBuilder deltaBuffer, List<string> completedTools,
        string? actualModelId, string? failureError, GiTurnReceipt? giReceipt, bool cancelledByStop, CancellationToken turnCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ModelSelected selected when !string.IsNullOrWhiteSpace(selected.Model.Model):
                return (selected.Model.Model, failureError, giReceipt, cancelledByStop);
            case AgentTurnEvent.TextChunk { Content.Length: > 0 } chunk:
                deltaBuffer.Append(chunk.Content);
                if (deltaBuffer.Length >= 48 || chunk.Content.IndexOfAny([' ', '\n', '.', '!', '?']) >= 0) { await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false); }
                return (actualModelId, failureError, giReceipt, cancelledByStop);
            default:
                await FlushDeltaAsync(conversation, replyId, deltaBuffer, turnCt).ConfigureAwait(false);
                return await HandleNonTextEventAsync(ev, conversation, replyId, turnWorkId, completedTools, actualModelId, failureError, giReceipt, cancelledByStop, turnCt).ConfigureAwait(false);
        }
    }

    private async Task<(string? ActualModelId, string? FailureError, GiTurnReceipt? GiReceipt, bool CancelledByStop)> HandleNonTextEventAsync(
        AgentTurnEvent ev, IConversation conversation, string replyId, string? turnWorkId, List<string> completedTools,
        string? actualModelId, string? failureError, GiTurnReceipt? giReceipt, bool cancelledByStop, CancellationToken turnCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts:
                await conversation.RecordToolCall(replyId, ts.CallId, ts.Name, ts.Arguments, turnCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolCompleted tc:
                completedTools.Add(tc.Name);
                await conversation.RecordToolResult(replyId, tc.CallId, tc.Name, tc.Result, ok: true, turnCt).ConfigureAwait(false);
                await AgentTurnContextLoader.TryAdvanceTurnWorkAsync(brain, context, turnWorkId, completedTools.Count, logger, turnCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf:
                await conversation.RecordToolResult(replyId, tf.CallId, tf.Name, tf.Message, ok: false, turnCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.Completed completed:
                giReceipt ??= completed.GiReceipt;
                break;
            case AgentTurnEvent.TurnFailed { Cancelled: true }:
            case AgentTurnEvent.TurnFailed when AgentTurnHelpers.IsCallerStopMessage(((AgentTurnEvent.TurnFailed)ev).Message):
                cancelledByStop = true;
                break;
            case AgentTurnEvent.TurnFailed failed:
                failureError = AgentTurnHelpers.SanitizeTurnError(failed.Message);
                break;
        }

        return (actualModelId, failureError, giReceipt, cancelledByStop);
    }

    private async Task<TurnDispatchResult> RunFallbackLlmAgentAsync(
        string handle, ModelSelection? resolvedModel, string instructions, AiMessage[] transcript, string? windowSummary,
        AiMessage inputMessage, IConversation conversation, string replyId, AgentDefinition? seated, IServiceProvider? scoped,
        EdgeAuthority? edge, Caller? capturedCaller, string conversationKey, ResonanceContextProvider provider, string? actualModelId, CancellationToken turnCt)
    {
        using var llmAdapter = new LlmContractChatClient(brain.Get<ILLM>(), resolvedModel);
        var fallbackTools = new List<string>();
        using var fastPathClient = new SystemOneFastPathChatClient(
            llmAdapter, provider, scoped, edge, capturedCaller, conversationKey, replyId, seated,
            onEventAsync: (ev, evCt) => RecordFallbackEventAsync(ev, conversation, replyId, fallbackTools, evCt));
        var agent = BuildFallbackAgent(handle, fastPathClient, resolvedModel, instructions, transcript, windowSummary, provider);

        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
        {
            var session = await agent.CreateSessionAsync(turnCt).ConfigureAwait(false);
            await foreach (var update in agent.RunStreamingAsync([InferenceMapping.ToChatMessage(inputMessage)], session, cancellationToken: turnCt).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.Text)) { await conversation.StreamDelta(replyId, update.Text, turnCt).ConfigureAwait(false); }
            }
        }

        var receipt = provider.CurrentReceipt;
        if (receipt is { UsedSystemOneFastPath: true } && !string.IsNullOrWhiteSpace(provider.FastPathModelId)) { actualModelId = provider.FastPathModelId; }
        return new TurnDispatchResult(fallbackTools.Count == 1 ? fallbackTools[0] : null, actualModelId, null, receipt, false);
    }

    private ChatClientAgent BuildFallbackAgent(
        string handle, IChatClient client, ModelSelection? resolvedModel, string instructions, AiMessage[] transcript, string? windowSummary, ResonanceContextProvider provider)
    {
        var history = new List<ChatMessage>(transcript.Length + 1);
        if (!string.IsNullOrWhiteSpace(windowSummary)) { history.Add(new(ChatRole.System, "Earlier conversation summary:\n" + windowSummary.Trim())); }
        history.AddRange(transcript.Select(InferenceMapping.ToChatMessage));
        return new ChatClientAgent(client, new ChatClientAgentOptions
        {
            Name = handle, UseProvidedChatClientAsIs = true,
            ChatOptions = new ChatOptions { Instructions = instructions, ModelId = resolvedModel?.Model },
            ChatHistoryProvider = new FixedHistoryProvider(history), AIContextProviders = [provider],
        }, loggerFactory);
    }

    private static async Task RecordFallbackEventAsync(AgentTurnEvent ev, IConversation conversation, string replyId, List<string> fallbackTools, CancellationToken evCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts:
                await conversation.RecordToolCall(replyId, ts.CallId, ts.Name, ts.Arguments, evCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolCompleted tc:
                fallbackTools.Add(tc.Name);
                await conversation.RecordToolResult(replyId, tc.CallId, tc.Name, tc.Result, ok: true, evCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf:
                await conversation.RecordToolResult(replyId, tf.CallId, tf.Name, tf.Message, ok: false, evCt).ConfigureAwait(false);
                break;
        }
    }
}
