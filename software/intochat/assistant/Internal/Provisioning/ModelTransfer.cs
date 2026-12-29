using System.Collections.Concurrent;
using System.Threading.Channels;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Orleans;
using IntoChat.Telemetry;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Orleans;
using Orleans.Runtime;
using Orleans.Utilities;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal enum TransferCommandAction
{
    StartOrResume = 0,
    Pause = 1,
    Cancel = 2,
    ImportOfflinePack = 3,
}

internal sealed record TransferCommand(
    string BrainId,
    string TransferGrainKey,
    ModelId ModelId,
    TransferCommandAction Action,
    string? OfflinePackPath = null);

internal sealed class ModelTransferQueue
{
    private readonly Channel<TransferCommand> _channel = Channel.CreateBounded<TransferCommand>(
        new BoundedChannelOptions(256)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
        });

    public ChannelWriter<TransferCommand> Writer => _channel.Writer;
    public ChannelReader<TransferCommand> Reader => _channel.Reader;
}

[GenerateSerializer, Alias("assistant.model-transfer-state")]
internal sealed class ModelTransferState
{
    [Id(0)] public ModelId ModelId { get; set; }
    [Id(1)] public TransferPhase Phase { get; set; } = TransferPhase.Queued;
    [Id(2)] public long BytesReceived { get; set; }
    [Id(3)] public long TotalBytes { get; set; }
    [Id(4)] public string? ETag { get; set; }
    [Id(5)] public bool PromoteWhenReady { get; set; }
    [Id(6)] public string? Error { get; set; }
    [Id(7)] public DateTimeOffset UpdatedUtc { get; set; }
    [Id(8)] public long SpeedBytesPerSec { get; set; }
    [Id(9)] public int? EtaSeconds { get; set; }
    [Id(10)] public string? OfflinePackPath { get; set; }
    [Id(11)] public DateTimeOffset? StartedUtc { get; set; }
}

[GrainType(IModelTransfer.TypeName)]
internal sealed class ModelTransfer(
    [PersistentState("model-transfer", "brain-state")] IPersistentState<ModelTransferState> state,
    ModelTransferQueue queue,
    TimeProvider clock) : Neuron<ModelTransferState>(state), IModelTransfer, IRemindable
{
    private const string WatchdogReminderName = "transfer-watchdog";

    public Task<TransferSnapshot> ReadAsync(CancellationToken ct = default)
        => Task.FromResult(ToSnapshot());

    public async Task<TransferSnapshot> EnqueueAsync(ModelId modelId, bool promoteWhenReady = false, CancellationToken ct = default)
    {
        if (State.Phase is TransferPhase.Downloading or TransferPhase.Ready && State.ModelId == modelId)
        {
            return ToSnapshot();
        }

        var now = clock.GetUtcNow();
        State.ModelId = modelId;
        State.Phase = TransferPhase.Queued;
        State.PromoteWhenReady = promoteWhenReady;
        State.Error = null;
        State.OfflinePackPath = null;
        State.StartedUtc ??= now;
        State.UpdatedUtc = now;
        await Save(State, []);
        await TryRegisterWatchdogAsync();
        await queue.Writer.WriteAsync(
            new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), modelId, TransferCommandAction.StartOrResume),
            ct);
        return ToSnapshot();
    }

    public async Task<TransferSnapshot> EnqueueOfflinePackAsync(
        ModelId modelId,
        string packFilePath,
        bool promoteWhenReady = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packFilePath);
        var now = clock.GetUtcNow();
        State.ModelId = modelId;
        State.Phase = TransferPhase.Queued;
        State.PromoteWhenReady = promoteWhenReady;
        State.Error = null;
        State.OfflinePackPath = packFilePath.Trim();
        State.StartedUtc ??= now;
        State.UpdatedUtc = now;
        await Save(State, []);
        await queue.Writer.WriteAsync(
            new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), modelId, TransferCommandAction.ImportOfflinePack, State.OfflinePackPath),
            ct);
        return ToSnapshot();
    }

    public async Task PauseAsync(CancellationToken ct = default)
    {
        State.Phase = TransferPhase.Paused;
        State.SpeedBytesPerSec = 0;
        State.EtaSeconds = null;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
        await queue.Writer.WriteAsync(
            new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), State.ModelId, TransferCommandAction.Pause),
            ct);
    }

    public async Task ResumeAsync(CancellationToken ct = default)
    {
        if (State.Phase is TransferPhase.Paused or TransferPhase.Failed or TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying)
        {
            State.Phase = TransferPhase.Queued;
            State.Error = null;
            State.UpdatedUtc = clock.GetUtcNow();
            await Save(State, []);
            await TryRegisterWatchdogAsync();
            await queue.Writer.WriteAsync(
                new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), State.ModelId, TransferCommandAction.StartOrResume),
                ct);
        }
    }

    public async Task CancelAsync(CancellationToken ct = default)
    {
        State.Phase = TransferPhase.Cancelled;
        State.SpeedBytesPerSec = 0;
        State.EtaSeconds = null;
        State.UpdatedUtc = clock.GetUtcNow();
        await Save(State, []);
        await TryUnregisterWatchdogAsync();
        await queue.Writer.WriteAsync(
            new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), State.ModelId, TransferCommandAction.Cancel),
            ct);
    }

    public async Task ReportCheckpointAsync(
        long bytesReceived,
        long totalBytes,
        string? etag,
        TransferPhase phase,
        string? error,
        long speedBytesPerSec = 0,
        int? etaSeconds = null,
        CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        State.BytesReceived = bytesReceived;
        State.TotalBytes = totalBytes;
        State.ETag = etag ?? State.ETag;
        State.Phase = phase;
        State.Error = error;
        State.SpeedBytesPerSec = speedBytesPerSec;
        State.EtaSeconds = etaSeconds;
        State.UpdatedUtc = now;
        await Save(State, []);

        if (phase is TransferPhase.Ready or TransferPhase.Failed or TransferPhase.Cancelled)
        {
            await TryUnregisterWatchdogAsync();
        }

        if (phase == TransferPhase.Ready)
        {
            if (State.StartedUtc is { } started)
            {
                var elapsedMs = Math.Max(0.0, (now - started).TotalMilliseconds);
                IntoChatTelemetry.OnboardingTimeToTier0Ms.Record(elapsedMs);
            }

            if (State.PromoteWhenReady && !string.IsNullOrWhiteSpace(State.ModelId.Value))
            {
                var role = ResolveDefaultRole(State.ModelId);
                try
                {
                    var registry = Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey));
                    _ = await registry.BindRoleAsync(role, State.ModelId, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                }
            }
        }
    }

    public async Task ReceiveReminder(string reminderName, TickStatus status)
    {
        if (!string.Equals(reminderName, WatchdogReminderName, StringComparison.Ordinal))
        {
            return;
        }

        if ((State.Phase is TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying
            || (State.Phase == TransferPhase.Paused && !string.IsNullOrWhiteSpace(State.Error)))
            && !string.IsNullOrWhiteSpace(State.ModelId.Value))
        {
            await queue.Writer.WriteAsync(
                new TransferCommand(Id.Brain.Value, this.GetPrimaryKeyString(), State.ModelId, TransferCommandAction.StartOrResume));
        }
        else
        {
            await TryUnregisterWatchdogAsync();
        }
    }

    private async Task TryRegisterWatchdogAsync()
    {
        try
        {
            await this.RegisterOrUpdateReminder(WatchdogReminderName, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
        }
    }

    private async Task TryUnregisterWatchdogAsync()
    {
        try
        {
            if (await this.GetReminder(WatchdogReminderName) is { } reminder)
            {
                await this.UnregisterReminder(reminder);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
        }
    }

    private static ModelRole ResolveDefaultRole(ModelId modelId)
    {
        if (KnownModels.Find(modelId.Value) is { } card)
        {
            return card.DefaultRole;
        }

        if (OfficialModelCatalog.Find(modelId.Value) is { } manifest)
        {
            if (manifest.Abilities.HasFlag(ModelAbilities.Embed)) { return ModelRole.Embed; }
            if (manifest.Abilities.HasFlag(ModelAbilities.Hear)) { return ModelRole.Hear; }
            if (manifest.Abilities.HasFlag(ModelAbilities.Speak)) { return ModelRole.Speak; }
            if (manifest.Abilities.HasFlag(ModelAbilities.Vision)) { return ModelRole.Vision; }
        }

        return ModelRole.Light;
    }

    private TransferSnapshot ToSnapshot() => new(
        State.ModelId,
        State.Phase,
        State.BytesReceived,
        State.TotalBytes,
        State.ETag,
        State.PromoteWhenReady,
        State.Error,
        State.UpdatedUtc,
        State.SpeedBytesPerSec,
        State.EtaSeconds);
}

[GenerateSerializer, Alias("assistant.model-provisioner-state")]
internal sealed class ProvisionerState
{
    [Id(0)] public List<string> TrackedModelIds { get; set; } = [];
    [Id(1)] public OnboardingPhase OnboardingPhase { get; set; } = OnboardingPhase.Tier0Instant;
    [Id(2)] public HardwareCapabilityProfile? LastHardwareProfile { get; set; }
}

[GrainType(IModelProvisioner.TypeName)]
internal sealed class ModelProvisioner(
    [PersistentState("model-provisioner", "brain-state")] IPersistentState<ProvisionerState> state,
    HardwareProbeService probe,
    ResumableCasDownloader downloader,
    ILogger<ModelProvisioner>? logger = null) : Neuron<ProvisionerState>(state), IModelProvisioner
{
    private const int MaxTrackedModels = 128;
    private readonly ObserverManager<ITransferProgressObserver> _observers = new(
        TimeSpan.FromMinutes(10),
        logger ?? NullLogger<ModelProvisioner>.Instance);

    public Task SubscribeProgressAsync(ITransferProgressObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _observers.Subscribe(observer, observer);
        return Task.CompletedTask;
    }

    public Task UnsubscribeProgressAsync(ITransferProgressObserver observer)
    {
        ArgumentNullException.ThrowIfNull(observer);
        _observers.Unsubscribe(observer);
        return Task.CompletedTask;
    }

    public Task NotifyProgressAsync(TransferProgressTick tick)
    {
        _observers.Notify(o => o.OnProgress(tick));
        return Task.CompletedTask;
    }

    public async Task<HardwareCapabilityProfile> ProbeHardwareAsync(CancellationToken ct = default)
    {
        var profile = probe.Probe(downloader.ResolveModelCacheRoot());
        State.LastHardwareProfile = profile;
        await Save(State, []);
        return profile;
    }

    public async Task<DownloadJob> EnsureInstalledAsync(ModelId modelId, bool promoteRoleWhenReady = false, CancellationToken ct = default)
    {
        TrackModel(modelId.Value);
        State.OnboardingPhase = OnboardingPhase.HydratingWave1;
        await Save(State, []);

        var transfer = GetTransfer(modelId);
        var snap = await transfer.EnqueueAsync(modelId, promoteRoleWhenReady, ct);
        return ToDownloadJob(snap);
    }

    public Task PauseAsync(ModelId modelId, CancellationToken ct = default)
        => GetTransfer(modelId).PauseAsync(ct);

    public Task ResumeAsync(ModelId modelId, CancellationToken ct = default)
        => GetTransfer(modelId).ResumeAsync(ct);

    public async Task UninstallAsync(ModelId modelId, CancellationToken ct = default)
    {
        await GetTransfer(modelId).CancelAsync(ct);
        downloader.DeleteCachedModel(modelId);
        State.TrackedModelIds.RemoveAll(id => string.Equals(id, modelId.Value, StringComparison.OrdinalIgnoreCase));
        await Save(State, []);
    }

    public async Task<DownloadJob> ImportOfflinePackAsync(string packFilePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packFilePath);
        var manifest = await OfflinePackCodec.ImportAsync(packFilePath, downloader, trustedPublicKey: null, ct);
        TrackModel(manifest.Id.Value);
        await Save(State, []);

        var totalBytes = manifest.Artifacts.Sum(static a => a.Bytes);
        var transfer = GetTransfer(manifest.Id);
        await transfer.ReportCheckpointAsync(totalBytes, totalBytes, etag: "offline-pack", TransferPhase.Ready, error: null, 0, 0, ct);
        var snap = await transfer.ReadAsync(ct);
        return ToDownloadJob(snap);
    }

    public async Task<string> ExportOfflinePackAsync(ModelId modelId, string destinationPackPath, CancellationToken ct = default)
    {
        var registry = Get<IModelRegistry>(this.PeerId<IModelRegistry>(IModelRegistry.DefaultKey));
        var manifests = await registry.ListManifestsAsync(ct);
        var manifest = manifests.FirstOrDefault(m => string.Equals(m.Id.Value, modelId.Value, StringComparison.OrdinalIgnoreCase))
            ?? OfficialModelCatalog.Find(modelId.Value)
            ?? throw new InvalidOperationException($"Model manifest '{modelId.Value}' was not found.");

        var modelDir = downloader.ResolveModelDirectory(modelId);
        return await OfflinePackCodec.ExportAsync(manifest, modelDir, destinationPackPath, signingKey: null, ct);
    }

    public Task<TransferSnapshot[]> ListTransfersAsync(CancellationToken ct = default)
        => State.TrackedModelIds.Count == 0
            ? Task.FromResult(Array.Empty<TransferSnapshot>())
            : Task.WhenAll(State.TrackedModelIds.Select(id => GetTransfer(new ModelId(id)).ReadAsync(ct)));

    public async Task<int> ReconcileTransfersAsync(CancellationToken ct = default)
    {
        var resumed = 0;
        foreach (var id in State.TrackedModelIds.ToArray())
        {
            var transfer = GetTransfer(new ModelId(id));
            var snap = await transfer.ReadAsync(ct);
            if (snap.Phase is TransferPhase.Queued or TransferPhase.Downloading or TransferPhase.Verifying
                || (snap.Phase == TransferPhase.Paused && !string.IsNullOrWhiteSpace(snap.Error)))
            {
                await transfer.ResumeAsync(ct);
                resumed++;
            }
        }

        return resumed;
    }

    private IModelTransfer GetTransfer(ModelId modelId)
        => Get<IModelTransfer>(new NeuronId(Id.Brain, IModelTransfer.TypeName, $"transfer/{modelId.Value}"));

    private void TrackModel(string modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return;
        }

        if (!State.TrackedModelIds.Any(id => string.Equals(id, modelId, StringComparison.OrdinalIgnoreCase)))
        {
            if (State.TrackedModelIds.Count >= MaxTrackedModels)
            {
                State.TrackedModelIds.RemoveAt(0);
            }

            State.TrackedModelIds.Add(modelId);
        }
    }

    private static DownloadJob ToDownloadJob(TransferSnapshot snap) => new(
        snap.ModelId,
        (DownloadState)(int)snap.Phase,
        snap.BytesReceived,
        snap.TotalBytes,
        snap.PromoteWhenReady,
        snap.Error,
        snap.SpeedBytesPerSec,
        snap.EtaSeconds);
}
