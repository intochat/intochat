using System.Globalization;
using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using DigitalBrain.Streams;
using Orleans.Concurrency;

namespace DigitalBrain.Runtime.Orleans.Streams;

[Alias("DigitalBrain.Runtime.Orleans.Streams.ISignalTopicObserver")]
internal interface ISignalTopicObserver : IGrainObserver
{
    [OneWay, Alias("OnSignalAsync")]
    Task OnSignalAsync(SequencedOrleansPayload item);
}

[Alias("DigitalBrain.Runtime.Orleans.Streams.ISignalTopicGrain")]
internal interface ISignalTopicGrain : IGrainWithStringKey
{
    [Alias("AppendAsync")]
    Task<long> AppendAsync(OrleansUtf8Payload envelope);

    [Alias("SubscribeAsync")]
    Task<StreamSubscriptionSnapshot> SubscribeAsync(ISignalTopicObserver observer, long afterSequence);

    [Alias("UnsubscribeAsync")]
    Task UnsubscribeAsync(ISignalTopicObserver observer);

    [Alias("ReadAfterAsync")]
    Task<SequencedOrleansPayload[]> ReadAfterAsync(long afterSequence, int maxCount);

    [Alias("CommitCursorAsync")]
    Task CommitCursorAsync(string subscriptionId, long cursor);

    [Alias("GetCommittedCursorAsync")]
    Task<long?> GetCommittedCursorAsync(string subscriptionId);
}

[BrainAffinePlacement]
internal sealed class SignalTopicGrain(IBrainPersistenceStore store) : Grain, ISignalTopicGrain
{
    private const int MaxRetainedPerTopic = 4096;
    private readonly Queue<SequencedOrleansPayload> _retained = new();
    private readonly HashSet<ISignalTopicObserver> _observers = [];
    private SignalStreamTopic _topic;
    private long _sequence;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        var key = this.GetPrimaryKeyString();
        var separator = key.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || separator >= key.Length - 1)
        {
            throw new FormatException($"'{key}' is not a valid SignalStreamTopic key.");
        }

        var brain = BrainId.Parse(key[..separator], CultureInfo.InvariantCulture);
        _topic = new SignalStreamTopic(brain, key[(separator + 1)..]);
        return base.OnActivateAsync(cancellationToken);
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        _observers.Clear();
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task<long> AppendAsync(OrleansUtf8Payload envelope)
    {
        var item = new SequencedOrleansPayload(++_sequence, envelope.Utf8Json);
        _retained.Enqueue(item);
        while (_retained.Count > MaxRetainedPerTopic) { _ = _retained.Dequeue(); }

        foreach (var observer in _observers)
        {
            _ = observer.OnSignalAsync(item);
        }

        return Task.FromResult(item.Cursor);
    }

    public Task<StreamSubscriptionSnapshot> SubscribeAsync(ISignalTopicObserver observer, long afterSequence)
    {
        ArgumentNullException.ThrowIfNull(observer);
        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);
        _ = _observers.Add(observer);
        SequencedOrleansPayload[] replay = [.. _retained.Where(r => r.Cursor > afterSequence)];
        return Task.FromResult(new StreamSubscriptionSnapshot(_sequence, replay));
    }

    public Task UnsubscribeAsync(ISignalTopicObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _ = _observers.Remove(observer);
        return Task.CompletedTask;
    }

    public Task<SequencedOrleansPayload[]> ReadAfterAsync(long afterSequence, int maxCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(afterSequence);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        SequencedOrleansPayload[] slice = [.. _retained.Where(r => r.Cursor > afterSequence).Take(maxCount)];
        return Task.FromResult(slice);
    }

    public async Task CommitCursorAsync(string subscriptionId, long cursor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        await store.CommitStreamCursorAsync(_topic, subscriptionId, cursor);
    }

    public async Task<long?> GetCommittedCursorAsync(string subscriptionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        return await store.GetStreamCursorAsync(_topic, subscriptionId);
    }
}
