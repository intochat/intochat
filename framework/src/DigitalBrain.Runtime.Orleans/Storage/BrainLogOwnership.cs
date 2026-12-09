namespace DigitalBrain.Runtime.Orleans;

/// <summary>How a silo proves it is the single writer of a brain's log.</summary>
public interface IBrainLogOwnership
{
    /// <summary>Claims the brain before the log touches its key or files.</summary>
    /// <exception cref="BrainNotOwnedException">Another writer holds the brain.</exception>
    Task<IBrainLogLease> ClaimAsync(string directory, string brainId, CancellationToken ct);
}

/// <summary>A held writer lock over a brain's log directory. Once lost, the log refuses to write.</summary>
public interface IBrainLogLease : IAsyncDisposable
{
    /// <summary>False once the claim is lost; never throws.</summary>
    bool IsHeld => true;

    /// <summary>Returns a mark for <see cref="EndWrite"/>.</summary>
    /// <exception cref="BrainNotOwnedException">The claim is lost.</exception>
    long BeginWrite() => 0;

    /// <summary>Ends a write started at <paramref name="started"/>.</summary>
    /// <exception cref="BrainNotOwnedException">The claim was lost, or the write took longer than the write cap.</exception>
    void EndWrite(long started) { }
}

/// <summary>Another writer owns the brain: this silo must not open or create its log.</summary>
public sealed class BrainNotOwnedException : IOException
{
    /// <summary>Creates the exception for <paramref name="brainId"/>.</summary>
    public BrainNotOwnedException(string brainId, Exception? inner = null)
        : base($"Brain '{brainId}' is owned by another writer.", inner) => BrainId = brainId;

    /// <summary>The brain.</summary>
    public string BrainId { get; }
}
