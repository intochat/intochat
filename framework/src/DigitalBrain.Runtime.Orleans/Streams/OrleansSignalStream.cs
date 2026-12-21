using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Streams;
using Microsoft.Extensions.DependencyInjection;
using Orleans.BroadcastChannel;
using Orleans.Runtime;
using Orleans.Streams;

namespace DigitalBrain.Runtime.Orleans.Streams;

public sealed class OrleansSignalStream(
    IServiceProvider services,
    IBrainPersistenceStore store,
    OrleansJsonCodec codec) : ISignalStream
{
    public const string PersistentStreamProviderName = "DigitalBrainPersistentStreams";
    public const string EphemeralBroadcastProviderName = "DigitalBrainEphemeralBroadcast";

    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly IBrainPersistenceStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly OrleansJsonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));

    public async ValueTask<StreamCursor> AppendAsync(
        SignalStreamTopic topic,
        SignalEnvelope envelope,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ct.ThrowIfCancellationRequested();
        var utf8 = _codec.Serialize(envelope);
        if (envelope.IsEphemeral)
        {
            await PublishEphemeralAsync(topic, new OrleansUtf8Payload(utf8));
            return StreamCursor.Start;
        }

        var sequence = await _store.AppendSignalWalAsync(topic, utf8, envelope.OccurredAt, ct);
        var stream = GetPersistentStream(topic);
        await stream.OnNextAsync(new SequencedOrleansPayload(sequence, utf8));
        return new StreamCursor(sequence);
    }

    public async IAsyncEnumerable<SequencedSignalEnvelope> ReadAsync(
        SignalStreamTopic topic,
        SubscriptionId? durableSubscriptionId = null,
        StreamCursor? resumeAfterCursor = null,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var startAfter = await ResolveStartCursorAsync(topic, durableSubscriptionId, resumeAfterCursor, ct);
        var channel = Channel.CreateUnbounded<SequencedSignalEnvelope>(new UnboundedChannelOptions { SingleReader = true });
        var handle = await GetPersistentStream(topic).SubscribeAsync(new ChannelStreamObserver(channel.Writer, _codec));
        try
        {
            var lastYielded = startAfter;
            await foreach (var replayed in ReplayWalAsync(topic, startAfter, ct))
            {
                lastYielded = replayed.Cursor.Sequence;
                yield return replayed;
            }
            await foreach (var live in channel.Reader.ReadAllAsync(ct))
            {
                if (live.Cursor.Sequence <= lastYielded) { continue; }
                lastYielded = live.Cursor.Sequence;
                yield return live;
            }
        }
        finally { _ = channel.Writer.TryComplete(); await handle.UnsubscribeAsync(); }
    }

    public ValueTask CommitCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        StreamCursor cursor,
        CancellationToken ct = default)
        => _store.CommitStreamCursorAsync(topic, subscriptionId, cursor, ct);

    public ValueTask<StreamCursor?> GetCommittedCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId subscriptionId,
        CancellationToken ct = default)
        => _store.GetStreamCursorAsync(topic, subscriptionId, ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private async Task PublishEphemeralAsync(SignalStreamTopic topic, OrleansUtf8Payload payload)
    {
        var provider = _services.GetRequiredKeyedService<IBroadcastChannelProvider>(EphemeralBroadcastProviderName);
        var channelId = ChannelId.Create($"digitalbrain.ephemeral.{topic.SignalType.Value}", topic.Brain.Value);
        var writer = provider.GetChannelWriter<OrleansUtf8Payload>(channelId);
        await writer.Publish(payload);
    }

    private IAsyncStream<SequencedOrleansPayload> GetPersistentStream(SignalStreamTopic topic)
    {
        var provider = _services.GetRequiredKeyedService<IStreamProvider>(PersistentStreamProviderName);
        var streamId = StreamId.Create($"digitalbrain.signals.{topic.SignalType.Value}", topic.Brain.Value);
        return provider.GetStream<SequencedOrleansPayload>(streamId);
    }

    private async ValueTask<long> ResolveStartCursorAsync(
        SignalStreamTopic topic,
        SubscriptionId? durableSubscriptionId,
        StreamCursor? resumeAfterCursor,
        CancellationToken ct)
    {
        if (resumeAfterCursor is not null)
        {
            return resumeAfterCursor.Value.Sequence;
        }

        if (durableSubscriptionId is not null)
        {
            var committed = await _store.GetStreamCursorAsync(topic, durableSubscriptionId.Value, ct);
            if (committed is not null)
            {
                return committed.Value.Sequence;
            }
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
                yield return new SequencedSignalEnvelope(new StreamCursor(entry.Sequence), envelope);
            }

            if (batch.Count < 256) { yield break; }
        }
    }

    private sealed class ChannelStreamObserver(
        ChannelWriter<SequencedSignalEnvelope> writer,
        OrleansJsonCodec codec) : IAsyncObserver<SequencedOrleansPayload>
    {
        public Task OnNextAsync(SequencedOrleansPayload item, StreamSequenceToken? token = null)
        {
            var envelope = codec.Deserialize<SignalEnvelope>(item.Utf8Json);
            _ = writer.TryWrite(new SequencedSignalEnvelope(new StreamCursor(item.Sequence), envelope));
            return Task.CompletedTask;
        }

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
