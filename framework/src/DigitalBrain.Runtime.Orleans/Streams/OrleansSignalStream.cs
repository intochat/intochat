using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Streams;

namespace DigitalBrain.Runtime.Orleans.Streams;

public sealed class OrleansSignalStream(
    IGrainFactory grainFactory,
    OrleansJsonCodec codec) : ISignalStream
{
    public async ValueTask<long> AppendAsync(
        SignalStreamTopic topic,
        SignalEnvelope envelope,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var payload = codec.Encode(envelope);
        return await GetTopicGrain(topic).AppendAsync(payload).WaitAsync(ct);
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        string? durableSubscriptionId = null,
        long? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var grain = GetTopicGrain(topic);
        var startAfter = await ResolveStartCursorAsync(grain, durableSubscriptionId, resumeAfterCursor, ct);
        var channel = CreateChannel();
        var observerRef = grainFactory.CreateObjectReference<ISignalTopicObserver>(new TopicObserver(channel.Writer));
        var subscribed = false;
        try
        {
            var snapshot = await grain.SubscribeAsync(observerRef, startAfter).WaitAsync(ct);
            subscribed = true;
            await foreach (var item in ReadSubscribedAsync(grain, snapshot, durableSubscriptionId, startAfter, channel.Reader, ct))
            {
                yield return item;
            }
        }
        finally { await CleanupObserverAsync(grain, observerRef, subscribed, channel.Writer); }
    }

    public ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        long cursor,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        ct.ThrowIfCancellationRequested();
        return new ValueTask(GetTopicGrain(topic).CommitCursorAsync(subscriptionId, cursor).WaitAsync(ct));
    }

    public ValueTask<long?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        string subscriptionId,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ct.ThrowIfCancellationRequested();
        return new ValueTask<long?>(GetTopicGrain(topic).GetCommittedCursorAsync(subscriptionId).WaitAsync(ct));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static Channel<SequencedOrleansPayload> CreateChannel()
        => Channel.CreateBounded<SequencedOrleansPayload>(new BoundedChannelOptions(1024)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private async IAsyncEnumerable<SequencedSignalEnvelope> ReadSubscribedAsync(
        ISignalTopicGrain grain,
        StreamSubscriptionSnapshot snapshot,
        string? durableSubscriptionId,
        long startAfter,
        ChannelReader<SequencedOrleansPayload> reader,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var lastYielded = startAfter;
        foreach (var item in snapshot.Replay)
        {
            if (item.Cursor <= lastYielded) { continue; }
            lastYielded = item.Cursor;
            yield return ToEnvelope(item);
            await AutoCommitAsync(grain, durableSubscriptionId, item.Cursor, ct);
        }

        await foreach (var item in ReadLiveAsync(grain, durableSubscriptionId, lastYielded, reader, ct))
        {
            yield return item;
        }
    }

    private async IAsyncEnumerable<SequencedSignalEnvelope> ReadLiveAsync(
        ISignalTopicGrain grain,
        string? durableSubscriptionId,
        long lastYielded,
        ChannelReader<SequencedOrleansPayload> reader,
        [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var live in reader.ReadAllAsync(ct))
        {
            if (live.Cursor <= lastYielded) { continue; }
            if (live.Cursor > lastYielded + 1)
            {
                await foreach (var missed in DrainGapAsync(grain, lastYielded, live.Cursor, ct))
                {
                    lastYielded = missed.Cursor;
                    yield return missed;
                    await AutoCommitAsync(grain, durableSubscriptionId, missed.Cursor, ct);
                }
            }

            if (live.Cursor <= lastYielded) { continue; }
            lastYielded = live.Cursor;
            yield return ToEnvelope(live);
            await AutoCommitAsync(grain, durableSubscriptionId, live.Cursor, ct);
        }
    }

    private ISignalTopicGrain GetTopicGrain(SignalStreamTopic topic)
        => grainFactory.GetGrain<ISignalTopicGrain>(topic.ToString());

    private SequencedSignalEnvelope ToEnvelope(SequencedOrleansPayload item)
        => new(item.Cursor, codec.Deserialize<SignalEnvelope>(item.Utf8Json));

    private static ValueTask AutoCommitAsync(
        ISignalTopicGrain grain,
        string? subscriptionId,
        long cursor,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(subscriptionId)) { return ValueTask.CompletedTask; }
        ct.ThrowIfCancellationRequested();
        return new ValueTask(grain.CommitCursorAsync(subscriptionId, cursor).WaitAsync(ct));
    }

    private static async ValueTask<long> ResolveStartCursorAsync(
        ISignalTopicGrain grain,
        string? durableSubscriptionId,
        long? resumeAfterCursor,
        CancellationToken ct)
    {
        if (resumeAfterCursor is { } cursor)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(cursor, nameof(resumeAfterCursor));
            return cursor;
        }

        if (!string.IsNullOrWhiteSpace(durableSubscriptionId))
        {
            var committed = await grain.GetCommittedCursorAsync(durableSubscriptionId).WaitAsync(ct);
            if (committed is not null) { return committed.Value; }
        }

        return 0L;
    }

    private async IAsyncEnumerable<SequencedSignalEnvelope> DrainGapAsync(
        ISignalTopicGrain grain,
        long afterCursor,
        long upToCursor,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var cursor = afterCursor;
        while (cursor + 1 < upToCursor)
        {
            var batch = await grain.ReadAfterAsync(cursor, 256).WaitAsync(ct);
            if (batch.Length == 0) { yield break; }
            foreach (var entry in batch)
            {
                if (entry.Cursor >= upToCursor) { yield break; }
                cursor = entry.Cursor;
                yield return ToEnvelope(entry);
            }

            if (batch.Length < 256) { yield break; }
        }
    }

    private async ValueTask CleanupObserverAsync(
        ISignalTopicGrain grain,
        ISignalTopicObserver observerRef,
        bool subscribed,
        ChannelWriter<SequencedOrleansPayload> writer)
    {
        _ = writer.TryComplete();
        try
        {
            if (subscribed) { await grain.UnsubscribeAsync(observerRef); }
        }
        catch (Exception ex) when (ex is OrleansException or ObjectDisposedException or OperationCanceledException)
        {
            Debug.WriteLine(ex.Message);
        }
        finally { grainFactory.DeleteObjectReference<ISignalTopicObserver>(observerRef); }
    }

    private sealed class TopicObserver(ChannelWriter<SequencedOrleansPayload> writer) : ISignalTopicObserver
    {
        public Task OnSignalAsync(SequencedOrleansPayload item)
        {
            _ = writer.TryWrite(item);
            return Task.CompletedTask;
        }
    }
}
