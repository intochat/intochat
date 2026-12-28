using System.Text.Json.Serialization;
using IntoChat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Sdk.AI;

[JsonConverter(typeof(JsonStringEnumConverter<TransferPhase>))]
public enum TransferPhase
{
    Queued = 0,
    Downloading = 1,
    Verifying = 2,
    Paused = 3,
    Ready = 4,
    Failed = 5,
    Cancelled = 6,
}

[JsonConverter(typeof(JsonStringEnumConverter<DownloadState>))]
public enum DownloadState
{
    Queued = 0,
    Downloading = 1,
    Verifying = 2,
    Paused = 3,
    Ready = 4,
    Failed = 5,
    Cancelled = 6,
}

[GenerateSerializer, Immutable, Alias("ai.transfer-snapshot")]
public sealed record TransferSnapshot(
    [property: Id(0)] ModelId ModelId,
    [property: Id(1)] TransferPhase Phase,
    [property: Id(2)] long BytesReceived,
    [property: Id(3)] long TotalBytes,
    [property: Id(4)] string? ETag = null,
    [property: Id(5)] bool PromoteWhenReady = false,
    [property: Id(6)] string? Error = null,
    [property: Id(7)] DateTimeOffset UpdatedUtc = default,
    [property: Id(8)] long SpeedBytesPerSec = 0,
    [property: Id(9)] int? EtaSeconds = null);

[GenerateSerializer, Immutable, Alias("ai.download-job")]
public sealed record DownloadJob(
    [property: Id(0)] ModelId ModelId,
    [property: Id(1)] DownloadState State,
    [property: Id(2)] long BytesReceived,
    [property: Id(3)] long TotalBytes,
    [property: Id(4)] bool PromoteRoleWhenReady = false,
    [property: Id(5)] string? Error = null,
    [property: Id(6)] long SpeedBytesPerSec = 0,
    [property: Id(7)] int? EtaSeconds = null);

[GenerateSerializer, Immutable, Alias("ai.transfer-progress-tick")]
public sealed record TransferProgressTick(
    [property: Id(0)] string BrainId,
    [property: Id(1)] ModelId ModelId,
    [property: Id(2)] TransferPhase Phase,
    [property: Id(3)] long BytesReceived,
    [property: Id(4)] long TotalBytes,
    [property: Id(5)] long SpeedBytesPerSec,
    [property: Id(6)] int? EtaSeconds = null,
    [property: Id(7)] string? Error = null,
    [property: Id(8)] DateTimeOffset TimestampUtc = default);

[GenerateSerializer, Immutable, Alias("ai.provisioner-install-request")]
public sealed record ProvisionerInstallRequest(
    [property: Id(0)] string Model,
    [property: Id(1)] bool PromoteWhenReady = false);

[GenerateSerializer, Signal("os.ai.download-progress")]
public sealed record DownloadProgressChanged(
    [property: Id(0)] ModelId ModelId,
    [property: Id(1)] DownloadState State,
    [property: Id(2)] long BytesReceived,
    [property: Id(3)] long TotalBytes,
    [property: Id(4)] string? Error = null) : Signal;

public interface ITransferProgressObserver : IGrainObserver
{
    [OneWay]
    void OnProgress(TransferProgressTick tick);
}

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IModelTransfer : INeuron
{
    public const string TypeName = "os.ai.model-transfer";
    public const string BroadcastChannelName = "ai.transfer-progress";

    static string Key(string brainId, ModelId model) => $"{brainId}/transfer/{model.Value}";

    [ReadOnly, AlwaysInterleave]
    Task<TransferSnapshot> ReadAsync(CancellationToken ct = default);

    Task<TransferSnapshot> EnqueueAsync(ModelId modelId, bool promoteWhenReady = false, CancellationToken ct = default);

    Task<TransferSnapshot> EnqueueOfflinePackAsync(ModelId modelId, string packFilePath, bool promoteWhenReady = false, CancellationToken ct = default);

    Task PauseAsync(CancellationToken ct = default);

    Task ResumeAsync(CancellationToken ct = default);

    Task CancelAsync(CancellationToken ct = default);

    Task ReportCheckpointAsync(
        long bytesReceived,
        long totalBytes,
        string? etag,
        TransferPhase phase,
        string? error,
        long speedBytesPerSec = 0,
        int? etaSeconds = null,
        CancellationToken ct = default);
}
