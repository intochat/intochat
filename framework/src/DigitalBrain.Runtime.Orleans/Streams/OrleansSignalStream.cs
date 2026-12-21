using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Streams;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Runtime;
using Orleans.Streams;

namespace DigitalBrain.Runtime.Orleans.Streams;

public sealed class OrleansSignalStream(
    IServiceProvider services,
    IBrainPersistenceStore store,
    OrleansJsonCodec codec) : ISignalStream
{
    public const string PersistentStreamProviderName = "DigitalBrainPersistentStreams";

    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly IBrainPersistenceStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));

    public async ValueTask<long> AppendAsync(
        SignalStreamTopic topic,
        SignalEnvelope envelope,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var utf8 = _codec.Serialize(envelope);
        var sequence = await _store.AppendSignalWalAsync(topic, utf8, envelope.OccurredAt, ct);
        var stream = GetPersistentStream(topic);
        await stream.OnNextAsync(new SequencedOrleansPayload(sequence, utf8));
        return sequence;
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        string? durableSubscriptionId = null,
        long? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var startAfter = await ResolveStartCursorAsync(topic, durableSubscriptionId, resumeAfterCursor, ct);
        var channel = Channel.CreateBounded<SequencedOrleansPayload>(
            new BoundedChannelOptions(1024) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
        var handle = await GetPersistentStream(topic).SubscribeAsync(new ChannelStreamObserver(channel.Writer));
        try
        {
            var lastYielded = startAfter;
            await foreach (var replayed in ReplayWalAsync(topic, startAfter, ct))
            {
                lastYielded = replayed.Cursor;
                yield return replayed;
            }
            await foreach (var live in channel.Reader.ReadAllAsync(ct))
            {
                if (live.Sequence <= lastYielded) { continue; }
                lastYielded = live.Sequence;
                var envelope = _codec.Deserialize<SignalEnvelope>(live.Utf8Json);
                yield return new SequencedSignalEnvelope(live.Sequence, envelope);
            }
        }
        finally { await SafeUnsubscribeAsync(handle, channel.Writer); }
    }

    public ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
        => _store.CommitStreamCursorAsync(topic, subscriptionId, cursor, ct);

    public ValueTask<long?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default)
        => _store.GetStreamCursorAsync(topic, subscriptionId, ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private IAsyncStream<SequencedOrleansPayload> GetPersistentStream(SignalStreamTopic topic)
    {
        var provider = _services.GetRequiredKeyedService<IStreamProvider>(PersistentStreamProviderName);
        var streamId = StreamId.Create($"digitalbrain.signals.{topic.SignalType}", topic.Brain.Value);
        return provider.GetStream<SequencedOrleansPayload>(streamId);
    }

    private async ValueTask<long> ResolveStartCursorAsync(
        SignalStreamTopic topic,
        string? durableSubscriptionId,
        long? resumeAfterCursor,
        CancellationToken ct)
    {
        if (resumeAfterCursor is not null) { return resumeAfterCursor.Value; }
        if (!string.IsNullOrWhiteSpace(durableSubscriptionId))
        {
            var committed = await _store.GetStreamCursorAsync(topic, durableSubscriptionId, ct);
            if (committed is not null) { return committed.Value; }
        }

        return 0L;
    }

    private async IAsyncEnumerable<SequencedSignalEnvelope> ReplayWalAsync(
        SignalStreamTopic topic,
        long startAfter,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var cursor = startAfter;
        while (true)
        {
            var batch = await _store.ReadSignalWalAsync(topic, cursor, 256, ct);
            if (batch.Count == 0) { yield break; }
            foreach (var entry in batch)
            {
                var envelope = _codec.Deserialize<SignalEnvelope>(entry.EnvelopeUtf8);
                cursor = entry.Sequence;
                yield return new SequencedSignalEnvelope(entry.Sequence, envelope);
            }

            if (batch.Count < 256) { yield break; }
        }
    }

    private static async ValueTask SafeUnsubscribeAsync(
        StreamSubscriptionHandle<SequencedOrleansPayload> handle,
        ChannelWriter<SequencedOrleansPayload> writer)
    {
        _ = writer.TryComplete();
        try
        {
            await handle.UnsubscribeAsync();
        }
        catch (OrleansException)
        {
            _ = writer.TryComplete();
        }
        catch (ObjectDisposedException)
        {
            _ = writer.TryComplete();
        }
        catch (OperationCanceledException)
        {
            _ = writer.TryComplete();
        }
    }

    private sealed class ChannelStreamObserver(
        ChannelWriter<SequencedOrleansPayload> writer) : IAsyncObserver<SequencedOrleansPayload>
    {
        public Task OnNextAsync(SequencedOrleansPayload item, StreamSequenceToken? token = null)
            => writer.WriteAsync(item).AsTask();

        public Task OnCompletedAsync()
        {
            _ = writer.TryComplete();
            return Task.CompletedTask;
        }

        public Task OnErrorAsync(Exception ex)
        {
            _ = writer.TryComplete(ex);
            return Task.CompletedTask;
        }
    }
}
