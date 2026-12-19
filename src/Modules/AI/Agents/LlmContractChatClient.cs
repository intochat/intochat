using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class FixedHistoryProvider(IReadOnlyList<ChatMessage> history) : ChatHistoryProvider
{
    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(InvokingContext context, CancellationToken cancellationToken = default)
        => new(history);
}

internal sealed class LlmContractChatClient(ILLM llm, ModelSelection? selection) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var req = BuildInferenceRequest(messages, options, selection);
        var result = await llm.Generate(req, cancellationToken).ConfigureAwait(false);
        return new ChatResponse([.. result.Messages.Select(InferenceMapping.ToChatMessage)])
        {
            ModelId = result.Model ?? req.Model?.Model,
        };
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var req = BuildInferenceRequest(messages, options, selection);
        await foreach (var update in llm.GenerateStreaming(req, cancellationToken).ConfigureAwait(false))
        {
            var text = string.Concat((update.Content ?? []).OfType<AiText>().Select(static t => t.Text));
            if (text.Length > 0)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, text)
                {
                    ModelId = update.Model ?? req.Model?.Model,
                };
            }
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }

    private static InferenceRequest BuildInferenceRequest(IEnumerable<ChatMessage> messages, ChatOptions? options, ModelSelection? fallbackSelection)
    {
        var aiMessages = new List<AiMessage>();
        if (!string.IsNullOrWhiteSpace(options?.Instructions))
        {
            aiMessages.Add(new AiMessage("system", [new AiText(options.Instructions)]));
        }

        foreach (var msg in messages)
        {
            aiMessages.Add(InferenceMapping.FromChatMessage(msg));
        }

        var model = !string.IsNullOrWhiteSpace(options?.ModelId)
            ? (fallbackSelection is null ? new ModelSelection(options.ModelId) : fallbackSelection with { Model = options.ModelId })
            : fallbackSelection;

        return new InferenceRequest([.. aiMessages], model);
    }
}
