using System.Collections.Concurrent;
using System.Diagnostics;
using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Orleans;
using Orleans.BroadcastChannel;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

/// <summary>
/// Host-level Data Plane worker executing resumable HTTP Range downloads, SHA-256 verification,
/// 4 Hz Orleans <c>BroadcastChannel</c> progress ticks, startup crash reconciliation, and
/// deduplicated <see cref="INotificationsInbox"/> milestone notifications completely outside
/// Orleans grain turns.
/// </summary>
internal sealed class ModelTransferWorker(
    ModelTransferQueue queue,
    IGrainFactory grains,
    ResumableCasDownloader downloader,
    TimeProvider clock,
    INeuronProxies? neuronProxies = null,
    IClusterClient? clusterClient = null,
    ILogger<ModelTransferWorker>? logger = null) : BackgroundService
{
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _activeTransfers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task> _runningTasks = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _ = ReconcileStartupTransfersAsync(stoppingToken);

        await foreach (var cmd in queue.Reader.ReadAllAsync(stoppingToken))
        {
            switch (cmd.Action)
            {
                case TransferCommandAction.Pause:
                case TransferCommandAction.Cancel:
                    CancelActive(cmd.TransferGrainKey);
                    break;

                case TransferCommandAction.StartOrResume:
                    StartTransferLoop(cmd, stoppingToken);
                    break;

                case TransferCommandAction.ImportOfflinePack:
                    StartOfflinePackImport(cmd, stoppingToken);
                    break;
            }
        }
    }

    private async Task ReconcileStartupTransfersAsync(CancellationToken ct)
    {
        var pendingBrains = new HashSet<string>(["local", "owner"], StringComparer.Ordinal);
        var totalResumed = 0;

        for (var attempt = 1; attempt <= 20 && pendingBrains.Count > 0 && !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500), clock, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            foreach (var brainName in pendingBrains.ToArray())
            {
                try
                {
                    var brainId = new BrainId(brainName);
                    using var callerScope = OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(brainId));
                    var provisionerId = new NeuronId(brainId, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey);
                    var provisioner = neuronProxies is not null
                        ? neuronProxies.Get<IModelProvisioner>(provisionerId)
                        : grains.GetGrain<IModelProvisioner>($"{brainId.Value}/{IModelProvisioner.DefaultKey}");
                    totalResumed += await provisioner.ReconcileTransfersAsync(ct);
                    pendingBrains.Remove(brainName);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogDebug(ex, "Startup transfer reconciliation attempt {Attempt} for brain '{Brain}' deferred.", attempt, brainName);
                }
            }
        }

        if (totalResumed > 0)
        {
            logger?.LogInformation("ModelTransferWorker reconciled and resumed {Count} incomplete model transfer(s) after startup.", totalResumed);
        }
    }

    private void StartTransferLoop(TransferCommand cmd, CancellationToken hostStoppingToken)
    {
        if (_activeTransfers.ContainsKey(cmd.TransferGrainKey))
        {
            return;
        }

        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken);
        if (!_activeTransfers.TryAdd(cmd.TransferGrainKey, linkedCts))
        {
            linkedCts.Dispose();
            return;
        }

        var task = Task.Run(() => RunDownloadAsync(cmd, linkedCts.Token), CancellationToken.None);
        _runningTasks[cmd.TransferGrainKey] = task;
    }

    private void StartOfflinePackImport(TransferCommand cmd, CancellationToken hostStoppingToken)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(hostStoppingToken);
        _activeTransfers[cmd.TransferGrainKey] = linkedCts;
        _runningTasks[cmd.TransferGrainKey] = Task.Run(async () =>
        {
            using var callerScope = OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(new BrainId(cmd.BrainId)));
            var transfer = grains.GetGrain<IModelTransfer>(cmd.TransferGrainKey);
            try
            {
                var manifest = await OfflinePackCodec.ImportAsync(cmd.OfflinePackPath!, downloader, trustedPublicKey: null, linkedCts.Token);
                var total = manifest.Artifacts.Sum(static a => a.Bytes);
                await transfer.ReportCheckpointAsync(total, total, "offline-pack", TransferPhase.Ready, null, 0, 0, CancellationToken.None);
                await PublishTickAsync(new TransferProgressTick(cmd.BrainId, manifest.Id, TransferPhase.Ready, total, total, 0, 0, null, clock.GetUtcNow()));
                await SendMilestoneNotificationAsync(
                    cmd.BrainId,
                    $"Model ready: {manifest.DisplayName}",
                    $"{manifest.DisplayName} passed Ed25519 + SHA-256 verification and is ready for local inference.",
                    $"model-ready:{manifest.Id.Value}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(ex, "Offline pack import failed for '{ModelId}'.", cmd.ModelId.Value);
                await transfer.ReportCheckpointAsync(0, 0, null, TransferPhase.Failed, ex.Message, 0, null, CancellationToken.None);
            }
            finally
            {
                CleanupActive(cmd.TransferGrainKey, linkedCts);
            }
        }, CancellationToken.None);
    }

    private async Task RunDownloadAsync(TransferCommand cmd, CancellationToken ct)
    {
        using var callerScope = OrleansCallerAmbient.Instance.Enter(Caller.OfKernel(new BrainId(cmd.BrainId)));
        var transfer = grains.GetGrain<IModelTransfer>(cmd.TransferGrainKey);
        try
        {
            var current = await transfer.ReadAsync(ct);
            var manifest = await ResolveManifestAsync(cmd.BrainId, cmd.ModelId, ct);
            if (manifest is null)
            {
                await transfer.ReportCheckpointAsync(current.BytesReceived, current.TotalBytes, current.ETag, TransferPhase.Failed, $"Manifest '{cmd.ModelId.Value}' not found.", 0, null, CancellationToken.None);
                await SendMilestoneNotificationAsync(
                    cmd.BrainId,
                    $"Download failed: {cmd.ModelId.Value}",
                    $"Model manifest '{cmd.ModelId.Value}' was not found in the verified catalog.",
                    $"model-failed:{cmd.ModelId.Value}");
                return;
            }

            var totalBytes = manifest.Artifacts.Sum(static a => a.Bytes);
            await transfer.ReportCheckpointAsync(current.BytesReceived, totalBytes, current.ETag, TransferPhase.Downloading, null, 0, null, ct);
            await PublishTickAsync(new TransferProgressTick(cmd.BrainId, manifest.Id, TransferPhase.Downloading, current.BytesReceived, totalBytes, 0, null, null, clock.GetUtcNow()));
            await SendMilestoneNotificationAsync(
                cmd.BrainId,
                $"Downloading: {manifest.DisplayName}",
                $"Started downloading {manifest.DisplayName} in the background.",
                $"model-started:{manifest.Id.Value}");

            var sink = new GrainCheckpointProgressSink(this, cmd.BrainId, manifest.Id, transfer, clock);
            _ = await downloader.DownloadAndVerifyManifestAsync(manifest, current.ETag, sink, ct);

            await transfer.ReportCheckpointAsync(totalBytes, totalBytes, sink.LastETag, TransferPhase.Ready, null, 0, 0, CancellationToken.None);
            await PublishTickAsync(new TransferProgressTick(cmd.BrainId, manifest.Id, TransferPhase.Ready, totalBytes, totalBytes, 0, 0, null, clock.GetUtcNow()));
            var isLanTransfer = sink.LastETag?.StartsWith("iroh-lan:", StringComparison.OrdinalIgnoreCase) == true;
            await SendMilestoneNotificationAsync(
                cmd.BrainId,
                isLanTransfer ? $"Model ready via LAN P2P: {manifest.DisplayName}" : $"Model ready: {manifest.DisplayName}",
                isLanTransfer
                    ? $"{manifest.DisplayName} transferred over LAN P2P (iroh-blobs) and passed SHA-256 verification."
                    : $"{manifest.DisplayName} passed SHA-256 verification and is ready for local inference.",
                $"model-ready:{manifest.Id.Value}");
        }
        catch (OperationCanceledException)
        {
            logger?.LogInformation("Transfer paused or cancelled for '{ModelId}'.", cmd.ModelId.Value);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            logger?.LogWarning(ex, "Transient network interruption during download of '{ModelId}'.", cmd.ModelId.Value);
            var snap = await transfer.ReadAsync(CancellationToken.None);
            await transfer.ReportCheckpointAsync(snap.BytesReceived, snap.TotalBytes, snap.ETag, TransferPhase.Paused, ex.Message, 0, null, CancellationToken.None);
            await SendMilestoneNotificationAsync(
                cmd.BrainId,
                $"Download paused: {cmd.ModelId.Value}",
                $"Download paused due to network interruption ({ex.Message}). IntoChat will resume automatically.",
                $"model-paused-network:{cmd.ModelId.Value}");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger?.LogWarning(ex, "Model transfer failed for '{ModelId}'.", cmd.ModelId.Value);
            var snap = await transfer.ReadAsync(CancellationToken.None);
            await transfer.ReportCheckpointAsync(snap.BytesReceived, snap.TotalBytes, snap.ETag, TransferPhase.Failed, ex.Message, 0, null, CancellationToken.None);
            await SendMilestoneNotificationAsync(
                cmd.BrainId,
                $"Download failed: {cmd.ModelId.Value}",
                ex.Message,
                $"model-failed:{cmd.ModelId.Value}");
        }
        finally
        {
            if (_activeTransfers.TryGetValue(cmd.TransferGrainKey, out var cts))
            {
                CleanupActive(cmd.TransferGrainKey, cts);
            }
        }
    }

    private async Task<ModelManifest?> ResolveManifestAsync(string brainId, ModelId modelId, CancellationToken ct)
    {
        try
        {
            var registryId = new NeuronId(new BrainId(brainId), IModelRegistry.TypeName, IModelRegistry.DefaultKey);
            var registry = neuronProxies is not null
                ? neuronProxies.Get<IModelRegistry>(registryId)
                : grains.GetGrain<IModelRegistry>(registryId.ToString());
            var manifests = await registry.ListManifestsAsync(ct);
            var match = manifests.FirstOrDefault(m => string.Equals(m.Id.Value, modelId.Value, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
        }

        return OfficialModelCatalog.Find(modelId.Value);
    }

    private async Task PublishTickAsync(TransferProgressTick tick)
    {
        try
        {
            var provId = new NeuronId(new BrainId(tick.BrainId), IModelProvisioner.TypeName, IModelProvisioner.DefaultKey);
            var prov = neuronProxies is not null
                ? neuronProxies.Get<IModelProvisioner>(provId)
                : grains.GetGrain<IModelProvisioner>(provId.ToString());
            await prov.NotifyProgressAsync(tick);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Observer progress notify skipped for '{ModelId}'.", tick.ModelId.Value);
        }

        if (clusterClient is null)
        {
            return;
        }

        try
        {
            var provider = clusterClient.GetBroadcastChannelProvider(IModelTransfer.BroadcastChannelName);
            var channelId = ChannelId.Create(IModelTransfer.BroadcastChannelName, tick.BrainId);
            var writer = provider.GetChannelWriter<TransferProgressTick>(channelId);
            await writer.Publish(tick);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "BroadcastChannel publish skipped for '{ModelId}'.", tick.ModelId.Value);
        }
    }

    private async Task SendMilestoneNotificationAsync(string brainId, string title, string body, string dedupeKey)
    {
        try
        {
            var inboxId = INotificationsInbox.Key(brainId);
            var inbox = neuronProxies is not null
                ? neuronProxies.Get<INotificationsInbox>(inboxId)
                : grains.GetGrain<INotificationsInbox>(inboxId.ToString());
            _ = await inbox.SendAsync(new NotificationRequest(
                Title: title,
                Body: body,
                Priority: NotificationPriority.Normal,
                Category: "ai.models",
                ActionUrl: "intochat://settings/ai",
                DedupeKey: dedupeKey));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Milestone notification delivery skipped for '{DedupeKey}'.", dedupeKey);
        }
    }

    private void CancelActive(string key)
    {
        if (_activeTransfers.TryRemove(key, out var cts))
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
            finally { cts.Dispose(); }
        }
    }

    private void CleanupActive(string key, CancellationTokenSource cts)
    {
        _activeTransfers.TryRemove(key, out _);
        _runningTasks.TryRemove(key, out _);
        try { cts.Dispose(); }
        catch (ObjectDisposedException) { }
    }

    private sealed class GrainCheckpointProgressSink(
        ModelTransferWorker worker,
        string brainId,
        ModelId modelId,
        IModelTransfer transfer,
        TimeProvider clock) : IModelDownloadProgressSink
    {
        private const long CheckpointIntervalBytes = 32L * 1024L * 1024L;
        private long _lastCheckpointTs = Stopwatch.GetTimestamp();
        private long _lastTickTs = Stopwatch.GetTimestamp();
        private long _lastCheckpointBytes;

        public string? LastETag { get; private set; }

        public async ValueTask OnProgressAsync(
            long bytesReceived,
            long totalBytes,
            string? etag,
            long speedBytesPerSec,
            int? etaSeconds,
            CancellationToken ct)
        {
            LastETag = etag ?? LastETag;
            var nowTs = Stopwatch.GetTimestamp();

            // Publish 4 Hz (250 ms) smooth UI progress ticks via Orleans observers (zero SQLite I/O)
            if (Stopwatch.GetElapsedTime(_lastTickTs, nowTs).TotalMilliseconds >= 250)
            {
                _lastTickTs = nowTs;
                await worker.PublishTickAsync(new TransferProgressTick(
                    brainId,
                    modelId,
                    TransferPhase.Downloading,
                    bytesReceived,
                    totalBytes,
                    speedBytesPerSec,
                    etaSeconds,
                    null,
                    clock.GetUtcNow()));
            }

            // Checkpoint durable grain state on first chunk and every ~15s or 32 MiB
            if (_lastCheckpointBytes == 0
                || Stopwatch.GetElapsedTime(_lastCheckpointTs, nowTs).TotalSeconds >= 15.0
                || (bytesReceived - _lastCheckpointBytes) >= CheckpointIntervalBytes)
            {
                _lastCheckpointTs = nowTs;
                _lastCheckpointBytes = bytesReceived;
                await transfer.ReportCheckpointAsync(
                    bytesReceived,
                    totalBytes,
                    LastETag,
                    TransferPhase.Downloading,
                    null,
                    speedBytesPerSec,
                    etaSeconds,
                    ct);
            }
        }

        public async ValueTask OnVerifyingAsync(long totalBytes, string? etag, CancellationToken ct)
        {
            LastETag = etag ?? LastETag;
            await transfer.ReportCheckpointAsync(totalBytes, totalBytes, LastETag, TransferPhase.Verifying, null, 0, 0, ct);
            await worker.PublishTickAsync(new TransferProgressTick(
                brainId,
                modelId,
                TransferPhase.Verifying,
                totalBytes,
                totalBytes,
                0,
                0,
                null,
                clock.GetUtcNow()));
        }
    }
}
