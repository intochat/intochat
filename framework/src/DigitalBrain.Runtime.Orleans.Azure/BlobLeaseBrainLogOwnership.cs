using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Logging;

namespace DigitalBrain.Runtime.Orleans.Azure;

internal interface IBrainLeaseClient
{
    Task<string?> TryAcquireAsync(string brainId, TimeSpan duration, CancellationToken ct);
    Task<bool> RenewAsync(string brainId, string leaseId, CancellationToken ct);
    Task ReleaseAsync(string brainId, string leaseId, CancellationToken ct);
}

internal sealed class AzureBrainLeaseClient(BlobContainerClient container, ILogger<AzureBrainLeaseClient> logger) : IBrainLeaseClient
{
    public async Task<string?> TryAcquireAsync(string brainId, TimeSpan duration, CancellationToken ct)
    {
        var blob = container.GetBlobClient(brainId);
        try { await blob.UploadAsync(BinaryData.Empty, overwrite: false, ct); }
        catch (RequestFailedException error) when (error.Status == 404 && string.Equals(error.ErrorCode, "ContainerNotFound", StringComparison.OrdinalIgnoreCase))
        {
            await container.CreateIfNotExistsAsync(cancellationToken: ct);
            try { await blob.UploadAsync(BinaryData.Empty, overwrite: false, ct); }
            catch (RequestFailedException retryError) when (retryError.Status is 409 or 412) { logger.LeaseBlobExists(retryError, brainId); }
        }
        catch (RequestFailedException error) when (error.Status is 409 or 412) { logger.LeaseBlobExists(error, brainId); }
        try { return (await blob.GetBlobLeaseClient(Guid.NewGuid().ToString()).AcquireAsync(duration, cancellationToken: ct)).Value.LeaseId; }
        catch (RequestFailedException error) when (error.Status == 409) { return null; }
    }

    public async Task<bool> RenewAsync(string brainId, string leaseId, CancellationToken ct)
    {
        try { await container.GetBlobClient(brainId).GetBlobLeaseClient(leaseId).RenewAsync(cancellationToken: ct); return true; }
        catch (RequestFailedException error) when (error.Status is 404 or 409 or 412) { return false; }
    }

    public async Task ReleaseAsync(string brainId, string leaseId, CancellationToken ct)
        => await container.GetBlobClient(brainId).GetBlobLeaseClient(leaseId).ReleaseAsync(cancellationToken: ct);
}

/// <summary>
/// Single-writer ownership of a brain across container revisions: a 60 s Azure Blob lease per brain renewed every 20 s,
/// with writes fenced 40 s after the last successful renewal so overlapping pods during rollouts can never corrupt a journal.
/// </summary>
public sealed class BlobLeaseBrainLogOwnership : IBrainLogOwnership
{
    public static readonly TimeSpan LeaseDuration = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan RenewalInterval = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan Fence = TimeSpan.FromSeconds(40);
    public static readonly TimeSpan DefaultClaimTimeout = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan DefaultWriteTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(5);

    private readonly IBrainLeaseClient client;
    private readonly TimeProvider time;
    private readonly ILogger<BlobLeaseBrainLogOwnership> logger;
    private readonly TimeSpan claimTimeout;
    private readonly TimeSpan writeTimeout;

    public BlobLeaseBrainLogOwnership(BlobContainerClient container, TimeProvider time, ILoggerFactory loggers, TimeSpan claimTimeout, TimeSpan writeTimeout)
        : this(new AzureBrainLeaseClient(container ?? throw new ArgumentNullException(nameof(container)),
                (loggers ?? throw new ArgumentNullException(nameof(loggers))).CreateLogger<AzureBrainLeaseClient>()),
            time, loggers.CreateLogger<BlobLeaseBrainLogOwnership>(), claimTimeout, writeTimeout)
    { }

    internal BlobLeaseBrainLogOwnership(IBrainLeaseClient client, TimeProvider time, ILogger<BlobLeaseBrainLogOwnership> logger, TimeSpan claimTimeout, TimeSpan writeTimeout)
    {
        this.client = client ?? throw new ArgumentNullException(nameof(client));
        this.time = time ?? throw new ArgumentNullException(nameof(time));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        this.claimTimeout = claimTimeout;
        this.writeTimeout = writeTimeout;
    }

    public async Task<IBrainLogLease> ClaimAsync(string directory, string brainId, CancellationToken ct)
    {
        var started = time.GetTimestamp();
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            var leaseId = await client.TryAcquireAsync(brainId, LeaseDuration, ct);
            if (leaseId is not null)
            {
                logger.LeaseAcquired(brainId);
                return new Lease(this, brainId, leaseId);
            }
            var remaining = claimTimeout - time.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
            {
                logger.LeaseHeldElsewhere(brainId);
                throw new BrainNotOwnedException(brainId);
            }
            await Task.Delay(delay < remaining ? delay : remaining, time, ct);
            delay = delay * 2 < MaxBackoff ? delay * 2 : MaxBackoff;
        }
    }

    private sealed class Lease : IBrainLogLease
    {
        private readonly BlobLeaseBrainLogOwnership owner;
        private readonly string brainId;
        private readonly string leaseId;
        private readonly ITimer timer;
        private readonly CancellationTokenSource stopping = new();
        private readonly Lock gate = new();
        private long lastRenewal;
        private bool lost;
        private bool disposed;
        private Task renewal = Task.CompletedTask;

        public Lease(BlobLeaseBrainLogOwnership owner, string brainId, string leaseId)
        {
            this.owner = owner;
            this.brainId = brainId;
            this.leaseId = leaseId;
            lastRenewal = owner.time.GetTimestamp();
            timer = owner.time.CreateTimer(_ => Renew(), null, RenewalInterval, RenewalInterval);
        }

        public bool IsHeld { get { lock (gate) { return !disposed && Check(); } } }

        public long BeginWrite()
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!Check()) { throw new BrainNotOwnedException(brainId); }
                return owner.time.GetTimestamp();
            }
        }

        public void EndWrite(long started)
        {
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!lost && owner.time.GetElapsedTime(started) > owner.writeTimeout) { MarkLost("write exceeded its time cap"); }
                if (!Check()) { throw new BrainNotOwnedException(brainId); }
            }
        }

        private bool Check()
        {
            if (!lost && owner.time.GetElapsedTime(lastRenewal) >= Fence) { MarkLost("no renewal within the fence"); }
            return !lost;
        }

        private void Renew()
        {
            lock (gate)
            {
                if (disposed || lost || !renewal.IsCompleted) { return; }
                renewal = RenewAsync();
            }
        }

        private async Task RenewAsync()
        {
            var attempt = owner.time.GetTimestamp();
            bool accepted;
            try { accepted = await owner.client.RenewAsync(brainId, leaseId, stopping.Token); }
            catch (OperationCanceledException) { return; }
            catch (Exception error)
            {
                owner.logger.RenewalFailed(error, brainId);
                return;
            }
            lock (gate)
            {
                if (disposed || lost) { return; }
                if (accepted) { lastRenewal = attempt; }
                else { MarkLost("renewal refused"); }
            }
        }

        private void MarkLost(string reason)
        {
            lost = true;
            owner.logger.LeaseLost(brainId, reason);
        }

        public async ValueTask DisposeAsync()
        {
            bool release;
            lock (gate)
            {
                if (disposed) { return; }
                disposed = true;
                release = !lost;
            }
            timer.Dispose();
            stopping.Cancel();
            if (release)
            {
                try
                {
                    await owner.client.ReleaseAsync(brainId, leaseId, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
                    owner.logger.LeaseReleased(brainId);
                }
                catch (Exception error) { owner.logger.ReleaseFailed(error, brainId); }
            }
            stopping.Dispose();
        }
    }
}

internal static partial class BrainLeaseLog
{
    [LoggerMessage(1, LogLevel.Debug, "Lease blob for {BrainId} exists already, possibly leased by another writer.")]
    public static partial void LeaseBlobExists(this ILogger logger, Exception error, string brainId);

    [LoggerMessage(2, LogLevel.Information, "Brain log lease acquired for {BrainId}.")]
    public static partial void LeaseAcquired(this ILogger logger, string brainId);

    [LoggerMessage(3, LogLevel.Warning, "Brain log lease for {BrainId} is held by another writer.")]
    public static partial void LeaseHeldElsewhere(this ILogger logger, string brainId);

    [LoggerMessage(4, LogLevel.Warning, "Brain log lease renewal for {BrainId} failed.")]
    public static partial void RenewalFailed(this ILogger logger, Exception error, string brainId);

    [LoggerMessage(5, LogLevel.Error, "Brain log lease for {BrainId} lost ({Reason}); writes are refused.")]
    public static partial void LeaseLost(this ILogger logger, string brainId, string reason);

    [LoggerMessage(6, LogLevel.Information, "Brain log lease released for {BrainId}.")]
    public static partial void LeaseReleased(this ILogger logger, string brainId);

    [LoggerMessage(7, LogLevel.Warning, "Brain log lease release for {BrainId} failed; it expires on its own.")]
    public static partial void ReleaseFailed(this ILogger logger, Exception error, string brainId);
}
