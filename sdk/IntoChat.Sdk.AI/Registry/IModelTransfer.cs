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
    [property: Id(7)] DateTimeOffset UpdatedUtc = default);

[GenerateSerializer, Immutable, Alias("ai.download-job")]
public sealed record DownloadJob(
    [property: Id(0)] ModelId ModelId,
    [property: Id(1)] DownloadState State,
    [property: Id(2)] long BytesReceived,
    [property: Id(3)] long TotalBytes,
    [property: Id(4)] bool PromoteRoleWhenReady = false,
    [property: Id(5)] string? Error = null);

[GenerateSerializer, Signal("os.ai.download-progress")]
public sealed record DownloadProgressChanged(
    [property: Id(0)] ModelId ModelId,
    [property: Id(1)] DownloadState State,
    [property: Id(2)] long BytesReceived,
    [property: Id(3)] long TotalBytes,
    [property: Id(4)] string? Error = null) : Signal;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IModelTransfer : INeuron
{
    public const string TypeName = "os.ai.model-transfer";

    static string Key(string brainId, ModelId model) => $"{brainId}/transfer/{model.Value}";

    [ReadOnly]
    Task<TransferSnapshot> ReadAsync(CancellationToken ct = default);

    Task<TransferSnapshot> EnqueueAsync(ModelId modelId, bool promoteWhenReady = false, CancellationToken ct = default);

    Task PauseAsync(CancellationToken ct = default);

    Task ResumeAsync(CancellationToken ct = default);

    Task CancelAsync(CancellationToken ct = default);

    Task ReportCheckpointAsync(
        long bytesReceived,
        long totalBytes,
        string? etag,
        TransferPhase phase,
        string? error,
        CancellationToken ct = default);
}
