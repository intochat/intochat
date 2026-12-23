using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Inference;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Resonance.Application;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Agents;

internal static class TurnFallbackRunner
{
    public static async Task<TurnDispatchResult> RunAsync(
        IServiceProvider? services, IBrain brain, ILoggerFactory? loggerFactory, string handle, ModelSelection? resolvedModel,
        string instructions, AiMessage[] transcript, string? windowSummary, AiMessage inputMessage, NeuronId threadNeuronId,
        string replyId, AgentDefinition? seated, IServiceProvider? scoped, CallerAuthority? edge, Caller? capturedCaller,
        string conversationKey, ResonanceContextProvider provider, string? actualModelId, CancellationToken turnCt)
    {
        using var llmAdapter = new LlmContractChatClient(brain.Get<ILLM>(), resolvedModel);
        var fallbackTools = new List<string>();
        using var fastPathClient = new SystemOneFastPathChatClient(
            llmAdapter, provider, scoped, edge, capturedCaller, conversationKey, replyId, seated,
            onEventAsync: (ev, evCt) => RecordEventAsync(ev, services, threadNeuronId, replyId, fallbackTools, evCt));
        var agent = BuildAgent(handle, fastPathClient, resolvedModel, instructions, transcript, windowSummary, provider, loggerFactory);

        using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
        {
            var session = await agent.CreateSessionAsync(turnCt).ConfigureAwait(false);
            await foreach (var update in agent.RunStreamingAsync([InferenceMapping.ToChatMessage(inputMessage)], session, cancellationToken: turnCt).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    await ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new StreamChatDelta(conversationKey, replyId, update.Text), turnCt).ConfigureAwait(false);
                }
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

    private static async Task RecordEventAsync(
        AgentTurnEvent ev, IServiceProvider? services, NeuronId threadNeuronId, string replyId, List<string> fallbackTools, CancellationToken evCt)
    {
        switch (ev)
        {
            case AgentTurnEvent.ToolStarted ts:
                await ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new RecordToolCallInternal(replyId, ts.CallId, ts.Name, ts.Arguments), evCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolCompleted tc:
                fallbackTools.Add(tc.Name);
                await ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new RecordToolResultInternal(replyId, tc.CallId, tc.Name, tc.Result, Ok: true), evCt).ConfigureAwait(false);
                break;
            case AgentTurnEvent.ToolFailed tf:
                await ChatRuntimeDispatcher.DispatchAsync(services, threadNeuronId, new RecordToolResultInternal(replyId, tf.CallId, tf.Name, tf.Message, Ok: false), evCt).ConfigureAwait(false);
                break;
        }
    }
}
