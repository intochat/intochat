namespace IntoChat.ComputeFabric.Domain;

public sealed class ComputePreemptedException(string message) : OperationCanceledException(message);

public sealed class ComputeLeaseHandle : IDisposable
{
    private readonly LocalPriorityScheduler _scheduler;
    private readonly CancellationTokenSource _leaseCts;
    private int _disposed;

    internal ComputeLeaseHandle(
        LocalPriorityScheduler scheduler,
        long leaseId,
        ComputePriority priority,
        CancellationToken callerToken)
    {
        _scheduler = scheduler;
        LeaseId = leaseId;
        Priority = priority;
        _leaseCts = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
    }

    public long LeaseId { get; }

    public ComputePriority Priority { get; }

    public CancellationToken ExecutionToken => _leaseCts.Token;

    public bool WasPreemptedByOwner { get; private set; }

    internal void Preempt()
    {
        WasPreemptedByOwner = true;
        try
        {
            _leaseCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            _leaseCts.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _scheduler.ReleaseLease(this);
        _leaseCts.Dispose();
    }
}

internal sealed class ComputeLeaseWaiter(long id, ComputePriority priority, CancellationToken callerToken)
{
    public long Id { get; } = id;
    public ComputePriority Priority { get; } = priority;
    public CancellationToken CallerToken { get; } = callerToken;
    public TaskCompletionSource<ComputeLeaseHandle> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<ComputeLeaseHandle> AttachCancellationAsync()
    {
        await using var reg = CallerToken.Register(static state =>
        {
            var w = (ComputeLeaseWaiter)state!;
            _ = w.Completion.TrySetCanceled(w.CallerToken);
        }, this);
        return await Completion.Task.ConfigureAwait(false);
    }
}
