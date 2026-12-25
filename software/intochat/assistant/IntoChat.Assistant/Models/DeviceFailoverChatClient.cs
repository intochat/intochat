using System.Runtime.CompilerServices;
using IntoChat.Devices;
using Microsoft.Extensions.AI;

namespace IntoChat.AI.Models;

public interface ICloudFallbackResolver
{
    Task<(IChatClient Client, ChatOptions? Options)> ResolveAsync(
        string reason,
        ChatOptions? options,
        CancellationToken ct = default);
}

internal sealed class DeviceFailoverChatClient(
    IChatClient primary,
    ICloudFallbackResolver fallbackResolver)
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
            var (client, fallbackOptions) = await fallbackResolver.ResolveAsync(unavailable.Message, options, cancellationToken).ConfigureAwait(false);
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
            await foreach (var update in activeFallback.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false)) { yield return update; }
            yield break;
        }

        var (receivedFirstDelta, fallbackReason) = (false, (string?)null);
        await using (var enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken).GetAsyncEnumerator(cancellationToken))
        {
            while (true)
            {
                var (hasNext, current, reason) = await TryReadNextAsync(enumerator, step == 0 && !receivedFirstDelta).ConfigureAwait(false);
                if (reason is not null) { fallbackReason = reason; break; }
                if (!hasNext) { yield break; }
                if (!string.IsNullOrEmpty(current!.Text) || current.Contents.Any(static c => c is not UsageContent)) { receivedFirstDelta = true; }
                yield return current;
            }
        }

        if (fallbackReason is not null)
        {
            var (client, fallbackOptions) = await fallbackResolver.ResolveAsync(fallbackReason, options, cancellationToken).ConfigureAwait(false);
            _fallbackClient = client;
            await foreach (var update in client.GetStreamingResponseAsync(messages, fallbackOptions ?? options, cancellationToken).ConfigureAwait(false)) { yield return update; }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _fallbackClient?.Dispose();
        }
        base.Dispose(disposing);
    }

    private static async Task<(bool HasNext, ChatResponseUpdate? Current, string? FallbackReason)> TryReadNextAsync(
        IAsyncEnumerator<ChatResponseUpdate> enumerator,
        bool canFailover)
    {
        try
        {
            return await enumerator.MoveNextAsync().ConfigureAwait(false)
                ? (true, enumerator.Current, null)
                : (false, null, null);
        }
        catch (DeviceUnavailableException unavailable) when (canFailover)
        {
            return (false, null, unavailable.Message);
        }
    }
}
