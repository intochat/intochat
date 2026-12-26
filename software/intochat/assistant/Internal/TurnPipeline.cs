using System.Text;
using IntoChat.AI.Memory;
using IntoChat.AI.Models;
using IntoChat.Assistant.Internal.Providers;
using IntoChat.Assistant.Internal.Tools;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.Memory;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using ModelRole = IntoChat.Sdk.AI.ModelRole;

namespace IntoChat.Assistant.Internal;

internal sealed class TurnPipeline(
    IProviderChatClientFactory clientFactory,
    CapabilityBelt belt,
    IOptions<AssistantOptions> options,
    TimeProvider clock)
{
    public async Task<AiAskResult> ExecuteTurnAsync(
        Func<IDecisionGate> getDecisionGate,
        Func<IMemory> getMemory,
        AgentTurnRequested req,
        IAgentTurnSink? sink,
        CancellationToken ct)
    {
        string? replyId = null;
        if (sink is not null)
        {
            replyId = await sink.BeginReplyAsync(req.AgentHandle, req.UserEntryId, ct);
        }

        try
        {
            // 1. System-1 Fast-Path via IDecisionGate (<1ms, 0 LLM tokens)
            if (options.Value.EnableSystemOneFastPath)
            {
                var gate = getDecisionGate();
                var receipt = await gate.EvaluateTurnAsync(req.ConversationId, req.AgentHandle, req.Prompt, ct);
                if (receipt.Allowed && !string.IsNullOrWhiteSpace(receipt.Reason))
                {
                    if (sink is not null && replyId is not null)
                    {
                        await sink.StreamDeltaAsync(replyId, receipt.Reason, ct);
                        await sink.CompleteReplyAsync(replyId, modelId: "system1/venn", ct: ct);
                    }

                    return new AiAskResult(receipt.Reason, ModelId: "system1/venn");
                }
            }

            // 2. SharedRoomOnly strictly strips owner memory, host filesystem, and owner secrets
            var memorySnippets = new List<string>();
            if (req.Authority.AllowsOwnerMemory)
            {
                var memory = getMemory();
                var recalled = await memory.SearchAsync(
                    new MemoryQuery(req.Prompt, MemoryScope.Brain, options.Value.MaxWokenZettels),
                    ct);
                foreach (var hit in recalled)
                {
                    if (!string.IsNullOrWhiteSpace(hit.Snippet))
                    {
                        memorySnippets.Add(hit.Snippet);
                    }
                }
            }

            // 3. Resolve provider client & apply CapabilityBelt (<= 12 local slots)
            var (client, modelId) = await clientFactory.CreateAsync(req.Role, req.ExplicitModel, ct);
            var tools = belt.SelectForTurn(req.Authority, maxLocalSlots: 12);
            var chatOptions = new ChatOptions { Tools = tools };

            var messages = new List<ChatMessage>();
            if (memorySnippets.Count > 0)
            {
                messages.Add(new ChatMessage(ChatRole.System, string.Join("\n", memorySnippets)));
            }

            messages.Add(new ChatMessage(ChatRole.User, req.Prompt));

            var buffer = new StringBuilder();
            await foreach (var update in client.GetStreamingResponseAsync(messages, chatOptions, ct))
            {
                if (string.IsNullOrEmpty(update.Text))
                {
                    continue;
                }

                buffer.Append(update.Text);
                if (sink is not null && replyId is not null)
                {
                    await sink.StreamDeltaAsync(replyId, update.Text, ct);
                }
            }

            var fullText = buffer.ToString();
            if (sink is not null && replyId is not null)
            {
                await sink.CompleteReplyAsync(replyId, modelId: modelId, ct: ct);
            }

            _ = clock.GetUtcNow();
            return new AiAskResult(fullText, ModelId: modelId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (sink is not null && replyId is not null)
            {
                await sink.FailReplyAsync(replyId, ex.Message, ct);
            }

            throw;
        }
    }

    public Task<AiAskResult> AskDirectAsync(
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
            AgentHandle: "ino",
            Prompt: prompt,
            Authority: AgentTurnAuthority.OwnerTrusted(),
            ReplySink: null,
            Role: role,
            ExplicitModel: explicitModel);

        return ExecuteTurnAsync(getDecisionGate, getMemory, req, sink: null, ct);
    }
}
