using System.Text.Json;
using Ambystech.Relate;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.RelateDb;

internal sealed partial class RelateCheckpointSync(
    BlobClient? checkpointBlob,
    BlobContainerClient? checkpointContainer,
    ILogger logger)
{
    private string DeltaPrefix => checkpointBlob is null ? string.Empty : $"{checkpointBlob.Name}.deltas.";

    public void HydrateFromBlobIfMissing(string localPath)
    {
        if (checkpointBlob is null) { return; }
        try
        {
            if (File.Exists(localPath) && new FileInfo(localPath).Length > 0) { return; }
            if (!checkpointBlob.Exists()) { return; }
            var tmp = $"{localPath}.hydrate.tmp";
            _ = checkpointBlob.DownloadTo(tmp);
            File.Move(tmp, localPath, overwrite: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointHydrationSkipped(logger, ex);
        }
    }

    public long ReplayDeltasIfPresent(RelateDatabase database)
    {
        if (checkpointContainer is null || string.IsNullOrEmpty(DeltaPrefix)) { return 0; }
        long lastSequence = 0;
        try
        {
            if (!checkpointContainer.Exists()) { return 0; }
            var deltaBlobs = new List<string>();
            foreach (var item in checkpointContainer.GetBlobs(BlobTraits.None, BlobStates.None, DeltaPrefix, CancellationToken.None))
            {
                deltaBlobs.Add(item.Name);
            }
            deltaBlobs.Sort(StringComparer.Ordinal);
            foreach (var blobName in deltaBlobs)
            {
                lastSequence = ReplaySingleBatch(database, blobName, lastSequence);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnDeltaReplaySkipped(logger, ex);
        }
        return lastSequence;
    }

    public async Task<bool> UploadDeltasAsync(IReadOnlyList<RelateMutationDelta> deltas, CancellationToken ct)
    {
        if (checkpointContainer is null || string.IsNullOrEmpty(DeltaPrefix) || deltas.Count == 0) { return false; }
        try
        {
            _ = await checkpointContainer.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);
            var blobName = BuildDeltaBlobName(deltas);
            var payload = SerializeBatch(deltas);
            _ = await checkpointContainer.GetBlobClient(blobName)
                .UploadAsync(BinaryData.FromBytes(payload), overwrite: true, cancellationToken: ct)
                .ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointUploadFailed(logger, ex);
            return false;
        }
    }

    public bool UploadDeltasSync(IReadOnlyList<RelateMutationDelta> deltas)
    {
        if (checkpointContainer is null || string.IsNullOrEmpty(DeltaPrefix) || deltas.Count == 0) { return false; }
        try
        {
            _ = checkpointContainer.CreateIfNotExists();
            var blobName = BuildDeltaBlobName(deltas);
            var payload = SerializeBatch(deltas);
            _ = checkpointContainer.GetBlobClient(blobName).Upload(BinaryData.FromBytes(payload), overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointUploadFailed(logger, ex);
            return false;
        }
    }

    private long ReplaySingleBatch(RelateDatabase database, string blobName, long lastSequence)
    {
        var download = checkpointContainer!.GetBlobClient(blobName).DownloadContent();
        var batch = JsonSerializer.Deserialize(download.Value.Content.ToMemory().Span, RelateDeltaJsonContext.Default.RelateDeltaBatch);
        if (batch is null || batch.Deltas.Count == 0) { return lastSequence; }

        using var session = database.OpenSession();
        foreach (var delta in batch.Deltas)
        {
            if (delta.Sequence <= lastSequence) { continue; }
            var parameters = RelateDeltaParameters.NormalizeForReplay(delta.Parameters);
            _ = parameters.Count > 0 ? session.Run(delta.Cypher, parameters) : session.Run(delta.Cypher);
            lastSequence = delta.Sequence;
        }
        return lastSequence;
    }

    private string BuildDeltaBlobName(IReadOnlyList<RelateMutationDelta> deltas)
        => $"{DeltaPrefix}{deltas[0].Sequence:D12}-{deltas[^1].Sequence:D12}.json";

    private static byte[] SerializeBatch(IReadOnlyList<RelateMutationDelta> deltas)
    {
        var batch = new RelateDeltaBatch(deltas[^1].Sequence, [.. deltas]);
        return JsonSerializer.SerializeToUtf8Bytes(batch, RelateDeltaJsonContext.Default.RelateDeltaBatch);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint hydration skipped.")]
    private static partial void WarnCheckpointHydrationSkipped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob delta replay skipped.")]
    private static partial void WarnDeltaReplaySkipped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint upload failed.")]
    private static partial void WarnCheckpointUploadFailed(ILogger logger, Exception exception);
}
