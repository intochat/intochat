using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI;

internal static class AgentTurnHelpers
{
    internal static bool IsCallerStopMessage(string? message) =>
        !string.IsNullOrWhiteSpace(message)
        && string.Equals(message.Trim(), "Stopped by caller.", StringComparison.OrdinalIgnoreCase);

    internal static string SanitizeTurnError(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        var trimmed = raw.Trim();
        if (trimmed.Contains("Response did not arrive on time", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("TimeoutException", StringComparison.OrdinalIgnoreCase))
        {
            return "The assistant took too long to respond. Please try again.";
        }

        if (trimmed.Contains('\n')
            || trimmed.Contains("IsAlwaysInterleave", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("neuron.host/", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Orleans.", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("System.", StringComparison.Ordinal)
            || trimmed.Contains("Microsoft.", StringComparison.Ordinal)
            || trimmed.Contains("   at ", StringComparison.Ordinal))
        {
            return "The assistant ran into a temporary error. Please try again.";
        }

        return trimmed;
    }

    internal static string NormalizeContextKey(string key, string brainId)
    {
        var trimmed = key.Trim().TrimStart('/');
        var prefix = brainId + "/";
        return trimmed.StartsWith(prefix, StringComparison.Ordinal) ? trimmed[prefix.Length..] : trimmed;
    }

    internal static ModelSelection? ResolveTurnModel(string? explicitModelId, ModelSelection? seatedModel)
    {
        if (!string.IsNullOrWhiteSpace(explicitModelId))
        {
            var trimmed = explicitModelId.Trim();
            return seatedModel is null ? new ModelSelection(trimmed) : seatedModel with { Model = trimmed };
        }

        return seatedModel;
    }

    internal static string BuildInstructions(
        string handle,
        AgentDefinition? seated,
        string ownerRulesBlock,
        string codebaseBlock,
        ResponseModality modality = ResponseModality.Text)
    {
        var basePrompt = !string.IsNullOrWhiteSpace(seated?.Instructions)
            ? seated.Instructions.Trim()
            : $"""
              You are @{handle}, a helpful personal assistant in IntoChat OS.
              Answer directly, clearly, and concisely; use your tools when needed and never invent tool names.
              """;

        var prompt = string.IsNullOrWhiteSpace(ownerRulesBlock)
            ? basePrompt
            : basePrompt + "\n\n" + ownerRulesBlock;
        if (!string.IsNullOrWhiteSpace(codebaseBlock))
        {
            prompt += "\n\n" + codebaseBlock;
        }

        if (modality == ResponseModality.Voice)
        {
            prompt += "\n\n" + VoiceSpeechSanitizer.AsdSte100VoiceDirective;
        }

        return prompt;
    }

    internal static bool DoesModelSupportVision(ModelSelection? selection, ModelCatalog? catalog)
    {
        if (!string.IsNullOrWhiteSpace(selection?.Model) && KnownModels.Find(selection.Model) is { } card)
        {
            return card.Can.HasFlag(Abilities.Vision);
        }

        return catalog is not null || selection?.Model is null;
    }

    internal static string FrameRoomSpeakerText(SenderIdentity sender, string text)
    {
        var framedBody = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\n  ", StringComparison.Ordinal);
        return $"[{SanitizeSpeakerToken(sender.DisplayName)} ({SanitizeSpeakerToken(sender.AccountId)})]: {framedBody}";
    }

    internal static string SanitizeSpeakerToken(string value)
        => value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Replace("[", "", StringComparison.Ordinal)
            .Replace("]", "", StringComparison.Ordinal)
            .Trim();

    internal static string NormalizeConversationKey(string conversationKey, BrainId brain)
    {
        var trimmed = string.IsNullOrWhiteSpace(conversationKey) ? "conversations/main" : conversationKey.Trim();
        return trimmed.StartsWith(brain.Value + "/", StringComparison.Ordinal)
            ? trimmed
            : new NeuronId(brain, "conversation", trimmed.TrimStart('/')).FullKey();
    }
}

internal sealed class FixedHistoryProvider(IReadOnlyList<ChatMessage> history) : global::Microsoft.Agents.AI.ChatHistoryProvider
{
    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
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
        var result = await llm.Generate(req, cancellationToken).ConfigureAwait(true);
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
        await foreach (var update in llm.GenerateStreaming(req, cancellationToken).ConfigureAwait(true))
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

    private static InferenceRequest BuildInferenceRequest(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        ModelSelection? fallbackSelection)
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
