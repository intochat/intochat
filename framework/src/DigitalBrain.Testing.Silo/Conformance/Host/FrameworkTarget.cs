using DigitalBrain.Hosting;

namespace DigitalBrain.Testing.Conformance.Host;

public sealed class FrameworkHostOptions
{
    public int? HistoryWindowSignals { get; init; }
    public TimeSpan? HistoryWindowAge { get; init; }
    public TimeSpan? StaleCursorAfter { get; init; }
    public bool DuplicateDelivery { get; init; }
}

public abstract class FrameworkTarget
{
    public abstract string Name { get; }
    public abstract Task<RunningTarget> StartHost(FrameworkHostOptions options, CancellationToken ct);
    public override string ToString() => Name;
}

public abstract class OrleansFrameworkTarget : FrameworkTarget
{
    public abstract Task<IInProcessHost> Start(CancellationToken ct);
}

public abstract class RunningTarget : IAsyncDisposable
{
    public abstract DigitalBrain.Access.EdgeAuthority Edge { get; }
    public abstract T Get<T>(NeuronId id) where T : class;
    public abstract Task Deactivate(NeuronId id);
    public abstract Task Restart(CancellationToken ct);
    public abstract void FailNextPublishAfterAppend(NeuronId publisher);
    public abstract void Advance(TimeSpan by);
    public abstract Task ForceCheckpoint(BrainId brain, CancellationToken ct);
    public abstract Task Idle();
    public abstract Task<int> SubscriptionCount(NeuronId subscriber, NeuronId source, Type signal);
    public abstract ValueTask DisposeAsync();
}
