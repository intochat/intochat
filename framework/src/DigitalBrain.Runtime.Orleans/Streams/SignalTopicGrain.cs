using DigitalBrain.Runtime.Orleans.Persistence;
using DigitalBrain.Runtime.Orleans.Placement;
using DigitalBrain.Runtime.Orleans.Serialization;
using Orleans.Concurrency;

namespace DigitalBrain.Runtime.Orleans.Streams;

[Alias("DigitalBrain.Runtime.Orleans.Streams.ISignalTopicObserver")]
internal interface ISignalTopicObserver : IGrainObserver
{
    [OneWay, Alias("OnSignalAsync")]
    Task OnSignalAsync(OrleansStreamItem item);
}

[Alias("DigitalBrain.Runtime.Orleans.Streams.ISignalTopicGrain")]
internal interface ISignalTopicGrain : IGrainWithStringKey
{
    [Alias("PublishAsync")]
    Task<long> PublishAsync(OrleansStreamItem item);

    [Alias("SubscribeAsync")]
    Task<long> SubscribeAsync(ISignalTopicObserver observer);

    [Alias("UnsubscribeAsync")]
    Task UnsubscribeAsync(ISignalTopicObserver observer);

    [Alias("CommitCursorAsync")]
    Task CommitCursorAsync(string subscriptionId, long cursor);

    [Alias("GetCommittedCursorAsync")]
    Task<long?> GetCommittedCursorAsync(string subscriptionId);
}

[BrainAffinePlacement]
internal sealed class SignalTopicGrain(IBrainPersistenceStore store) : Grain, ISignalTopicGrain
{
    private readonly HashSet<ISignalTopicObserver> _observers = [];
    private string _topicKey = string.Empty;
    private long _sequence;

    public override Task OnActivateAsync(CancellationToken cancellationToken)
    {
        _topicKey = this.GetPrimaryKeyString();
        return base.OnActivateAsync(cancellationToken);
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        _observers.Clear();
        return base.OnDeactivateAsync(reason, cancellationToken);
    }

    public Task<long> PublishAsync(OrleansStreamItem item)
    {
        var sequenced = item with { Cursor = ++_sequence };
        foreach (var observer in _observers)
        {
            _ = observer.OnSignalAsync(sequenced);
        }

        return Task.FromResult(sequenced.Cursor);
    }

    public Task<long> SubscribeAsync(ISignalTopicObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _ = _observers.Add(observer);
        return Task.FromResult(_sequence);
    }

    public Task UnsubscribeAsync(ISignalTopicObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _ = _observers.Remove(observer);
        return Task.CompletedTask;
    }

    public async Task CommitCursorAsync(string subscriptionId, long cursor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        await store.CommitStreamCursorAsync(_topicKey, subscriptionId, cursor);
    }

    public async Task<long?> GetCommittedCursorAsync(string subscriptionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subscriptionId);
        return await store.GetStreamCursorAsync(_topicKey, subscriptionId);
    }
}
