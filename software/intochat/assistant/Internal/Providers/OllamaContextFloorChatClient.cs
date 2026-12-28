using IntoChat.Telemetry;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class OllamaContextFloorChatClient(
    IChatClient innerClient,
    int minContextTokens = 16_384,
    int maxContextTokens = 131_072) : DelegatingChatClient(innerClient)
{
    public override Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        return base.GetResponseAsync(materialized, EnsureContextFloor(materialized, options), cancellationToken);
    }

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var materialized = messages as IReadOnlyList<ChatMessage> ?? [.. messages];
        return base.GetStreamingResponseAsync(materialized, EnsureContextFloor(materialized, options), cancellationToken);
    }

    private ChatOptions EnsureContextFloor(IReadOnlyList<ChatMessage> messages, ChatOptions? options)
    {
        var estimatedChars = messages.Sum(static m => m.Text?.Length ?? 0)
            + (options?.Tools?.Count ?? 0) * 600;
        var estimatedTokens = (estimatedChars / 3) + 4_096;

        var requiredTokens = estimatedTokens;
        if (options?.AdditionalProperties?.TryGetValue("num_ctx", out var existing) == true
            && existing is int requestedCtx
            && requestedCtx > requiredTokens)
        {
            requiredTokens = requestedCtx;
        }

        var target = NextPowerOfTwo(Math.Max(minContextTokens, requiredTokens));
        var clamped = Math.Clamp(target, minContextTokens, maxContextTokens);

        var cloned = options?.Clone() ?? new ChatOptions();
        cloned.AdditionalProperties ??= [];
        cloned.AdditionalProperties["num_ctx"] = clamped;
        IntoChatTelemetry.AiContextFloorApplied.Add(1, new KeyValuePair<string, object?>("num_ctx", clamped));
        return cloned;
    }

    private static int NextPowerOfTwo(int value)
    {
        var p = 16_384;
        while (p < value && p < 1_048_576)
        {
            p <<= 1;
        }

        return p;
    }
}
