using System.Runtime.CompilerServices;
using System.Text;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;

namespace IntoChat.Software.Assistant.Internal.Providers;

internal sealed class ReasoningStreamSanitizerChatClient(IChatClient innerClient)
    : DelegatingChatClient(innerClient)
{
    private const string OpenTag = "<think>";
    private const string CloseTag = "</think>";

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken);
        foreach (var message in response.Messages)
        {
            if (message.Role != ChatRole.Assistant || message.Contents.Count == 0)
            {
                continue;
            }

            var inThink = false;
            var carry = new StringBuilder(32);
            var sanitized = new List<AIContent>(message.Contents.Count + 1);

            foreach (var content in message.Contents)
            {
                if (content is not TextContent tc || string.IsNullOrEmpty(tc.Text))
                {
                    if (carry.Length > 0)
                    {
                        DrainBuffer(carry, ref inThink, sanitized, flushTail: true);
                    }

                    sanitized.Add(content);
                    continue;
                }

                carry.Append(tc.Text);
                DrainBuffer(carry, ref inThink, sanitized, flushTail: false);
            }

            if (carry.Length > 0)
            {
                DrainBuffer(carry, ref inThink, sanitized, flushTail: true);
            }

            message.Contents.Clear();
            foreach (var item in sanitized)
            {
                message.Contents.Add(item);
            }
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var inThink = false;
        var carry = new StringBuilder(32);
        string? lastAuthorName = null;
        string? lastResponseId = null;
        string? lastMessageId = null;
        string? lastModelId = null;
        DateTimeOffset? lastCreatedAt = null;
        ChatFinishReason? pendingFinishReason = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            lastAuthorName = update.AuthorName ?? lastAuthorName;
            lastResponseId = update.ResponseId ?? lastResponseId;
            lastMessageId = update.MessageId ?? lastMessageId;
            lastModelId = update.ModelId ?? lastModelId;
            lastCreatedAt = update.CreatedAt ?? lastCreatedAt;

            var outContents = new List<AIContent>(update.Contents.Count + 1);
            foreach (var content in update.Contents)
            {
                if (content is not TextContent tc || string.IsNullOrEmpty(tc.Text))
                {
                    outContents.Add(content);
                    continue;
                }

                carry.Append(tc.Text);
                DrainBuffer(carry, ref inThink, outContents, flushTail: false);
            }

            if (outContents.Count > 0)
            {
                var next = new ChatResponseUpdate(update.Role, outContents)
                {
                    AuthorName = update.AuthorName,
                    ResponseId = update.ResponseId,
                    MessageId = update.MessageId,
                    ModelId = update.ModelId,
                    CreatedAt = update.CreatedAt,
                    FinishReason = update.FinishReason ?? pendingFinishReason,
                };
                pendingFinishReason = null;
                yield return next;
            }
            else if (update.FinishReason is not null)
            {
                pendingFinishReason = update.FinishReason;
            }
        }

        var finalContents = new List<AIContent>(1);
        if (carry.Length > 0)
        {
            DrainBuffer(carry, ref inThink, finalContents, flushTail: true);
        }

        if (finalContents.Count > 0 || pendingFinishReason is not null)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, finalContents)
            {
                AuthorName = lastAuthorName,
                ResponseId = lastResponseId,
                MessageId = lastMessageId,
                ModelId = lastModelId,
                CreatedAt = lastCreatedAt,
                FinishReason = pendingFinishReason,
            };
        }
    }

    private static void DrainBuffer(StringBuilder buf, ref bool inThink, List<AIContent> sink, bool flushTail)
    {
        while (buf.Length > 0)
        {
            var text = buf.ToString();
            if (!inThink)
            {
                var closeIdx = text.IndexOf(CloseTag, StringComparison.OrdinalIgnoreCase);
                var openIdx = text.IndexOf(OpenTag, StringComparison.OrdinalIgnoreCase);
                if (closeIdx >= 0 && (openIdx < 0 || closeIdx < openIdx))
                {
                    // Orphan </think> emitted without an opening <think> (e.g. Ollama/Qwen3 post-tool turns).
                    // Reclassify any preceding TextContent in this chunk + pre-tag text as reasoning.
                    for (var i = 0; i < sink.Count; i++)
                    {
                        if (sink[i] is TextContent prior && !string.IsNullOrEmpty(prior.Text))
                        {
                            sink[i] = new TextReasoningContent(prior.Text);
                        }
                    }

                    if (closeIdx > 0)
                    {
                        Emit(text[..closeIdx], isReasoning: true, sink);
                    }

                    buf.Remove(0, closeIdx + CloseTag.Length);
                    TrimLeadingWhitespace(buf);
                    IntoChatTelemetry.AiReasoningTagsStripped.Add(1);
                    continue;
                }
            }

            var needle = inThink ? CloseTag : OpenTag;
            var idx = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                if (idx > 0)
                {
                    Emit(text[..idx], inThink, sink);
                }

                buf.Remove(0, idx + needle.Length);
                inThink = !inThink;
                if (!inThink)
                {
                    TrimLeadingWhitespace(buf);
                    IntoChatTelemetry.AiReasoningTagsStripped.Add(1);
                }

                continue;
            }

            if (flushTail)
            {
                Emit(text, inThink, sink);
                if (inThink)
                {
                    IntoChatTelemetry.AiReasoningTagsStripped.Add(1);
                }

                buf.Clear();
                return;
            }

            var keep = inThink
                ? PartialTagSuffixLength(text, CloseTag)
                : Math.Max(PartialTagSuffixLength(text, OpenTag), PartialTagSuffixLength(text, CloseTag));
            var safeLen = text.Length - keep;
            if (safeLen > 0)
            {
                Emit(text[..safeLen], inThink, sink);
                buf.Remove(0, safeLen);
            }

            return;
        }
    }

    private static void TrimLeadingWhitespace(StringBuilder buf)
    {
        var i = 0;
        while (i < buf.Length && char.IsWhiteSpace(buf[i]))
        {
            i++;
        }

        if (i > 0)
        {
            buf.Remove(0, i);
        }
    }

    private static void Emit(string segment, bool isReasoning, List<AIContent> sink)
        => sink.Add(isReasoning ? new TextReasoningContent(segment) : new TextContent(segment));

    private static int PartialTagSuffixLength(string text, string tag)
    {
        var max = Math.Min(text.Length, tag.Length - 1);
        for (var len = max; len > 0; len--)
        {
            if (text.AsSpan(text.Length - len).Equals(tag.AsSpan(0, len), StringComparison.OrdinalIgnoreCase))
            {
                return len;
            }
        }

        return 0;
    }
}
