using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Conversations;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal static class TurnFallbackRunner
{
    public static async Task<TurnDispatchResult> RunAsync(
        IBrain brain, ILoggerFactory? loggerFactory, string handle, ModelSelection? resolvedModel, string instructions,
        AiMessage[] transcript, string? windowSummary, AiMessage inputMessage, IConversation conversation, string replyId,
        AgentDefinition? seated, IServiceProvider? scoped, EdgeAuthority? edge, Caller? capturedCaller,
        string conversationKey, ResonanceContextProvider provider, string? actualModelId, CancellationToken turnCt)
    {
        using var llmAdapter = new LlmContractChatClient(brain.Get<ILLM>(), resolvedModel);
        var fallbackTools = new List<string>();
        using var fastPathClient = new SystemOneFastPathChatClient(
            llmAdapter, provider, scoped, edge, capturedCaller, conversationKey, replyId, seated,
            onEventAsync: (ev, evCt) => RecordEventAsync(ev, conversation, replyId, fallbackTools, evCt));
        var agent = BuildAgent(handle, fastPathClient, resolvedModel, instructions, transcript, windowSummary, provider, loggerFactory);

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

    private static ChatClientAgent BuildAgent(
        string handle, IChatClient client, ModelSelection? resolvedModel, string instructions,
        AiMessage[] transcript, string? windowSummary, ResonanceContextProvider provider, ILoggerFactory? loggerFactory)
    {
        var history = new List<ChatMessage>(transcript.Length + 1);
        if (!string.IsNullOrWhiteSpace(windowSummary)) { history.Add(new(ChatRole.System, "Earlier conversation summary:\n" + windowSummary.Trim())); }
        history.AddRange(transcript.Select(InferenceMapping.ToChatMessage));
        return new ChatClientAgent(client, new ChatClientAgentOptions
        {
            Name = handle,
            UseProvidedChatClientAsIs = true,
            ChatOptions = new ChatOptions { Instructions = instructions, ModelId = resolvedModel?.Model },
            ChatHistoryProvider = new ConversationGrainHistoryProvider(history),
            AIContextProviders = [provider],
        }, loggerFactory);
    }

    private static async Task RecordEventAsync(AgentTurnEvent ev, IConversation conversation, string replyId, List<string> fallbackTools, CancellationToken evCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts: await conversation.RecordToolCall(replyId, ts.CallId, ts.Name, ts.Arguments, evCt).ConfigureAwait(false); break;
            case AgentTurnEvent.ToolCompleted tc:
                fallbackTools.Add(tc.Name);
                await conversation.RecordToolResult(replyId, tc.CallId, tc.Name, tc.Result, ok: true, evCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf: await conversation.RecordToolResult(replyId, tf.CallId, tf.Name, tf.Message, ok: false, evCt).ConfigureAwait(false); break;
        }
    }
}
