using System.Runtime.CompilerServices;
using IntoChat.OS.Modules.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Models;

/// <summary>
/// MEAI <see cref="DelegatingChatClient"/> that intercepts step-0 <see cref="DeviceUnavailableException"/>
/// (before any token or content delta is emitted) and transparently switches to the brain's cloud fallback
/// <see cref="IChatClient"/>.
/// </summary>
internal sealed class DeviceFailoverChatClient(
    IChatClient primary,
    Func<string, ChatOptions?, CancellationToken, Task<(IChatClient Client, ChatOptions? Options)>> resolveCloudFallback)
    : DelegatingChatClient(primary)
{
    private IChatClient? _fallbackClient;
    private int _step;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var step = Interlocked.Increment(ref _step) - 1;
        if (_fallbackClient is { } activeFallback)
        {
            return await activeFallback.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        }
        catch (DeviceUnavailableException unavailable) when (step == 0)
        {
            var (client, fallbackOptions) = await resolveCloudFallback(unavailable.Message, options, cancellationToken).ConfigureAwait(false);
            _fallbackClient = client;
            return await client.GetResponseAsync(messages, fallbackOptions ?? options, cancellationToken).ConfigureAwait(false);
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var step = Interlocked.Increment(ref _step) - 1;
        if (_fallbackClient is { } activeFallback)
        {
            await foreach (var update in activeFallback.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
            yield break;
        }

        var receivedFirstDelta = false;
        string? fallbackReason = null;
        await using (var enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                ChatResponseUpdate current;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                    {
                        yield break;
                    }
                    current = enumerator.Current;
                }
                catch (DeviceUnavailableException unavailable) when (step == 0 && !receivedFirstDelta)
                {
                    fallbackReason = unavailable.Message;
                    break;
                }

                if (!string.IsNullOrEmpty(current.Text) || current.Contents.Any(static c => c is not UsageContent))
                {
                    receivedFirstDelta = true;
                }
                yield return current;
            }
        }

        if (fallbackReason is not null)
        {
            var (client, fallbackOptions) = await resolveCloudFallback(fallbackReason, options, cancellationToken).ConfigureAwait(false);
            _fallbackClient = client;
            await foreach (var update in client.GetStreamingResponseAsync(messages, fallbackOptions ?? options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fallbackClient?.Dispose();
            _fallbackClient = null;
        }
        base.Dispose(disposing);
    }
}
