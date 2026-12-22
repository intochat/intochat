using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DigitalBrain.Engine;
using DigitalBrain.Engine.Runtime;
using DigitalBrain.Runtime.Orleans.Serialization;

namespace DigitalBrain.Runtime.Orleans.Streams;

public sealed class OrleansSignalStream(
    IGrainFactory grainFactory,
    OrleansJsonCodec codec) : ISignalStream
{
    public async ValueTask PublishAsync(
        BrainId brainId,
        Impulse<Signal> impulse,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var encoded = codec.EncodeSignal(impulse.Signal);
        var item = new OrleansStreamItem(
            0L,
            impulse.Cause.ToString(),
            impulse.Source?.ToString(),
            encoded.TypeName,
            encoded.Utf8Json);
        _ = await GetTopicGrain(brainId, encoded.TypeName).PublishAsync(item).WaitAsync(ct);
    }

    public async IAsyncEnumerable<Impulse<TSignal>> SubscribeAsync<TSignal>(
        BrainId brainId,
        NeuronTarget source,
        [EnumeratorCancellation] CancellationToken ct = default) where TSignal : Signal
    {
        var grain = GetTopicGrain(brainId, SignalName.Of<TSignal>());
        var channel = CreateChannel();
        var observer = new TopicObserver(channel.Writer);
        var observerRef = grainFactory.CreateObjectReference<ISignalTopicObserver>(observer);
        var subscribed = false;
        try
        {
            _ = await grain.SubscribeAsync(observerRef).WaitAsync(ct);
            subscribed = true;
            await foreach (var item in channel.Reader.ReadAllAsync(ct))
            {
                if (TryDecodeMatching<TSignal>(item, source, out var impulse))
                {
                    yield return impulse;
                }
            }
        }
        finally { await CleanupObserverAsync(grain, observer, observerRef, subscribed, channel.Writer); }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private ISignalTopicGrain GetTopicGrain(BrainId brainId, string signalType)
        => grainFactory.GetGrain<ISignalTopicGrain>($"{brainId.Value}:{signalType}");

    private static Channel<OrleansStreamItem> CreateChannel()
        => Channel.CreateBounded<OrleansStreamItem>(new BoundedChannelOptions(1024)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false,
        });

    private bool TryDecodeMatching<TSignal>(
        OrleansStreamItem item,
        NeuronTarget source,
        out Impulse<TSignal> impulse) where TSignal : Signal
    {
        NeuronId? parsedSource = null;
        if (item.SourceNeuronId is not null)
        {
            if (!NeuronId.TryParse(item.SourceNeuronId, CultureInfo.InvariantCulture, out var id))
            {
                impulse = default;
                return false;
            }

            parsedSource = id;
        }

        if (source != NeuronTarget.All && (parsedSource is null || !source.Matches(parsedSource.Value)))
        {
            impulse = default;
            return false;
        }

        var signal = codec.DecodeSignal<TSignal>(item.SignalUtf8);
        var cause = CauseId.Parse(item.CauseId, CultureInfo.InvariantCulture);
        impulse = new Impulse<TSignal>(cause, parsedSource, signal);
        return true;
    }

    private async ValueTask CleanupObserverAsync(
        ISignalTopicGrain grain,
        TopicObserver observer,
        ISignalTopicObserver observerRef,
        bool subscribed,
        ChannelWriter<OrleansStreamItem> writer)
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
        finally
        {
            grainFactory.DeleteObjectReference<ISignalTopicObserver>(observerRef);
            GC.KeepAlive(observer);
        }
    }

    private sealed class TopicObserver(ChannelWriter<OrleansStreamItem> writer) : ISignalTopicObserver
    {
        public Task OnSignalAsync(OrleansStreamItem item)
        {
            _ = writer.TryWrite(item);
            return Task.CompletedTask;
        }
    }
}
