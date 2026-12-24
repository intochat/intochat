using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Devices.Runtimes.Ollama;

/// <summary>
/// Normalizes Ollama Qwen3 / DeepSeek / abliterated reasoning streams so neither <c>&lt;think&gt;...&lt;/think&gt;</c>
/// nor prefix-before-orphan-<c>&lt;/think&gt;</c> leaks into visible assistant text (<c>TextContent</c>), routing
/// hidden chain-of-thought cleanly into <c>TextReasoningContent</c>.
/// </summary>
public sealed class OllamaReasoningStreamFilter(IChatClient inner) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var message in response.Messages)
        {
            if (message.Role == ChatRole.Assistant)
            {
                SanitizeMessageContents(message.Contents);
            }
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var splitter = new OllamaStreamReasoningSplitter();
        ChatResponseUpdate? lastTemplate = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            lastTemplate = update;
            var nonText = new List<AIContent>();
            var chunkText = new StringBuilder();
            foreach (var item in update.Contents)
            {
                if (item is TextContent tc) { chunkText.Append(tc.Text); }
                else { nonText.Add(item); }
            }

            if (chunkText.Length > 0)
            {
                var (reasoning, visible) = splitter.Push(chunkText.ToString());
                if (reasoning.Length > 0) { nonText.Add(new TextReasoningContent(reasoning)); }
                if (visible.Length > 0) { nonText.Add(new TextContent(visible)); }
            }

            if (nonText.Count > 0 || update.FinishReason is not null)
            {
                yield return CloneWithContents(update, nonText);
            }
        }

        var (tailReasoning, tailVisible) = splitter.Flush();
        if ((tailReasoning.Length > 0 || tailVisible.Length > 0) && lastTemplate is not null)
        {
            var tail = new List<AIContent>(2);
            if (tailReasoning.Length > 0) { tail.Add(new TextReasoningContent(tailReasoning)); }
            if (tailVisible.Length > 0) { tail.Add(new TextContent(tailVisible)); }
            yield return CloneWithContents(lastTemplate, tail);
        }
    }

    internal static (string Reasoning, string Visible) SplitStatic(string raw)
    {
        if (string.IsNullOrEmpty(raw)) { return (string.Empty, string.Empty); }
        var splitter = new OllamaStreamReasoningSplitter();
        var (r1, v1) = splitter.Push(raw);
        var (r2, v2) = splitter.Flush();
        return (r1 + r2, (v1 + v2).TrimStart('\r', '\n'));
    }

    private static void SanitizeMessageContents(IList<AIContent> contents)
    {
        var combined = new StringBuilder();
        var hasText = false;
        foreach (var item in contents)
        {
            if (item is TextContent tc && !string.IsNullOrEmpty(tc.Text))
            {
                hasText = true;
                combined.Append(tc.Text);
            }
        }

        if (!hasText) { return; }
        var (reasoning, visible) = SplitStatic(combined.ToString());
        if (reasoning.Length == 0) { return; }

        for (var i = contents.Count - 1; i >= 0; i--)
        {
            if (contents[i] is TextContent) { contents.RemoveAt(i); }
        }

        contents.Insert(0, new TextReasoningContent(reasoning));
        if (visible.Length > 0) { contents.Add(new TextContent(visible)); }
    }

    private static ChatResponseUpdate CloneWithContents(ChatResponseUpdate src, IList<AIContent> contents)
        => new(src.Role, contents)
        {
            AuthorName = src.AuthorName,
            CreatedAt = src.CreatedAt,
            FinishReason = src.FinishReason,
            MessageId = src.MessageId,
            ModelId = src.ModelId,
            ResponseId = src.ResponseId,
            RawRepresentation = src.RawRepresentation,
            AdditionalProperties = src.AdditionalProperties,
        };
}
