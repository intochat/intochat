using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace IntoChat.BrainHost.AI;

public sealed class FallbackChatClient(IChatClient primary, IChatClient fallback) : DelegatingChatClient(primary)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            return await fallback.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var emitted = false;
        await using var enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            bool hasNext;
            try
            {
                hasNext = await enumerator.MoveNextAsync().ConfigureAwait(false);
            }
            catch (HttpRequestException) when (!emitted)
            {
                break;
            }

            if (!hasNext)
            {
                yield break;
            }

            emitted = true;
            yield return enumerator.Current;
        }

        await foreach (var update in fallback.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            yield return update;
        }
    }
}
