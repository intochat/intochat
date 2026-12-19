using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Ambystech.Relate;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.RelateDb;

internal sealed partial class RelateCheckpointSync(
    string? storePath,
    BlobClient? checkpointBlob,
    BlobContainerClient? checkpointContainer,
    ILogger logger)
{
    private Azure.ETag? _etag;

    public void HydrateFromBlobIfMissing(string localPath)
    {
        if (checkpointBlob is null) { return; }
        try
        {
            if (File.Exists(localPath) && new FileInfo(localPath).Length > 0)
            {
                if (checkpointBlob.Exists()) { _etag = checkpointBlob.GetProperties().Value.ETag; }
                return;
            }
            if (!checkpointBlob.Exists()) { return; }
            var tmp = $"{localPath}.hydrate.tmp";
            var response = checkpointBlob.DownloadTo(tmp);
            File.Move(tmp, localPath, overwrite: true);
            _etag = response.Headers.ETag;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointHydrationSkipped(logger, ex);
        }
    }

    public async Task<bool> UploadSnapshotAsync(Func<string, bool> copySnapshot, CancellationToken ct)
    {
        if (checkpointBlob is null || string.IsNullOrWhiteSpace(storePath)) { return false; }
        var snapshotTemp = $"{storePath}.checkpoint.tmp";
        try
        {
            if (!copySnapshot(snapshotTemp)) { return false; }
            if (checkpointContainer is not null)
            {
                await checkpointContainer.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);
            }
            await using var fs = new FileStream(snapshotTemp, FileMode.Open, FileAccess.Read, FileShare.Read);
            var uploaded = await checkpointBlob.UploadAsync(fs, BuildUploadOptions(), ct).ConfigureAwait(false);
            _etag = uploaded.Value.ETag;
            return true;
        }
        catch (RequestFailedException conflict) when (conflict.Status == 412)
        {
            await RefreshEtagAsync(ct).ConfigureAwait(false);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointUploadFailed(logger, ex);
            return false;
        }
        finally { CleanupTemp(snapshotTemp); }
    }

    public bool UploadSnapshotSync(Func<string, bool> copySnapshot)
    {
        if (checkpointBlob is null || string.IsNullOrWhiteSpace(storePath)) { return false; }
        var snapshotTemp = $"{storePath}.checkpoint.tmp";
        try
        {
            if (!copySnapshot(snapshotTemp)) { return false; }
            checkpointContainer?.CreateIfNotExists();
            using var fs = new FileStream(snapshotTemp, FileMode.Open, FileAccess.Read, FileShare.Read);
            var uploaded = checkpointBlob.Upload(fs, BuildUploadOptions());
            _etag = uploaded.Value.ETag;
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnCheckpointUploadFailed(logger, ex);
            return false;
        }
        finally { CleanupTemp(snapshotTemp); }
    }

    private BlobUploadOptions BuildUploadOptions()
    {
        var options = new BlobUploadOptions();
        if (_etag is { } etag) { options.Conditions = new BlobRequestConditions { IfMatch = etag }; }
        return options;
    }

    private async Task RefreshEtagAsync(CancellationToken ct)
    {
        try
        {
            var props = await checkpointBlob!.GetPropertiesAsync(cancellationToken: ct).ConfigureAwait(false);
            _etag = props.Value.ETag;
        }
        catch (Exception inner) when (inner is not OperationCanceledException)
        {
            WarnRefreshEtagFailed(logger, inner);
        }
    }

    private void CleanupTemp(string snapshotTemp)
    {
        try { if (File.Exists(snapshotTemp)) { File.Delete(snapshotTemp); } }
        catch (Exception cleanupEx) { WarnCleanupTempFailed(logger, cleanupEx); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint hydration skipped.")]
    private static partial void WarnCheckpointHydrationSkipped(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "RelateDB Blob checkpoint upload failed.")]
    private static partial void WarnCheckpointUploadFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refreshing RelateDB checkpoint ETag failed.")]
    private static partial void WarnRefreshEtagFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cleaning RelateDB checkpoint temp file failed.")]
    private static partial void WarnCleanupTempFailed(ILogger logger, Exception exception);
}
