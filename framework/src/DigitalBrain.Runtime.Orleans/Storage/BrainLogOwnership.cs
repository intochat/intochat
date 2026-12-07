namespace DigitalBrain.Runtime.Orleans;

/// <summary>How a silo proves it is the single writer of a brain's log.</summary>
public interface IBrainLogOwnership
{
    /// <summary>Claims the brain before the log touches its key or files.</summary>
    /// <exception cref="BrainNotOwnedException">Another writer holds the brain.</exception>
    Task<IBrainLogLease> ClaimAsync(string directory, string brainId, CancellationToken ct);
}

/// <summary>A held writer lock over a brain's log directory.</summary>
public interface IBrainLogLease : IAsyncDisposable;

/// <summary>Another writer owns the brain: this silo must not open or create its log.</summary>
public sealed class BrainNotOwnedException : IOException
{
    /// <summary>Creates the exception for <paramref name="brainId"/>.</summary>
    public BrainNotOwnedException(string brainId, Exception? inner = null)
        : base($"Brain '{brainId}' is owned by another writer.", inner) => BrainId = brainId;

    /// <summary>The brain.</summary>
    public string BrainId { get; }
}
