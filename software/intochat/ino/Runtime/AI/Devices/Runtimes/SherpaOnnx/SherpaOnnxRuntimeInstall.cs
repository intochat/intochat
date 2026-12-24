using System.Threading.Channels;
using IntoChat.Host.Execution;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Runtimes.SherpaOnnx;

internal sealed partial class SherpaOnnxRuntime
{
    private bool TryBuildInstallSpec(ModelId id, out InstallTargetSpec? spec, out string? error)
    {
        var isKokoro = id == KnownModels.Kokoro82M.Id;
        var isSupertonic = id == KnownModels.Supertonic3.Id;
        if (!isKokoro && !isSupertonic)
        {
            spec = null;
            error = $"sherpa-onnx does not serve model '{id.Value}'.";
            return false;
        }

        if (isSupertonic && (_assets.SupertonicArchiveUrl is null || string.IsNullOrWhiteSpace(_assets.SupertonicArchiveSha256)))
        {
            spec = null;
            error = "Supertonic 3 assets are not configured.";
            return false;
        }

        spec = isKokoro
            ? new InstallTargetSpec(true, _assets.KokoroArchiveUrl, _assets.KokoroArchiveSha256, SherpaModels.KokoroArchiveName, SherpaModels.KokoroDirectoryName, SherpaModels.KokoroModelFileName, "Kokoro", KokoroDirectory, _assets.TotalBytes)
            : new InstallTargetSpec(false, _assets.SupertonicArchiveUrl!, _assets.SupertonicArchiveSha256!, SherpaModels.SupertonicArchiveName, SherpaModels.SupertonicDirectoryName, SherpaModels.SupertonicVocoderFileName, "Supertonic 3", SupertonicDirectory, _assets.SupertonicTotalBytes);
        error = null;
        return true;
    }

    private async Task RunInstallAsync(ModelId id, InstallTargetSpec spec, ChannelWriter<InstallProgress> writer, CancellationToken ct)
    {
        Directory.CreateDirectory(ModelDirectory);
        var stagingDir = Path.Combine(ModelDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(stagingDir, "extract"));
        long downloadedTotal = 0;

        try
        {
            writer.TryWrite(new InstallProgress(id, InstallState.Downloading, 0, 0, spec.TotalBytes));
            downloadedTotal = await DownloadSherpaAssetsAsync(id, spec, stagingDir, writer, ct).ConfigureAwait(false);
            await ExtractAndSwapAsync(spec, Path.Combine(stagingDir, spec.ArchiveName), Path.Combine(stagingDir, "extract"), Path.Combine(stagingDir, SherpaModels.VadFileName), ct).ConfigureAwait(false);
            writer.TryWrite(new InstallProgress(id, InstallState.Ready, 100, spec.TotalBytes, spec.TotalBytes));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            _logger.LogWarning(error, "Failed installing {Model} for sherpa-onnx.", id.Value);
            writer.TryWrite(new InstallProgress(id, InstallState.Failed, 0, downloadedTotal, spec.TotalBytes, $"Install failed: {error.Message}"));
        }
        finally
        {
            TryDeleteDirectory(stagingDir);
            writer.TryComplete();
        }
    }

    private async Task<long> DownloadSherpaAssetsAsync(
        ModelId id,
        InstallTargetSpec spec,
        string stagingDir,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        using var client = _http.CreateClient(HttpClientName);
        var archiveFile = Path.Combine(stagingDir, spec.ArchiveName);
        var vadTempFile = Path.Combine(stagingDir, SherpaModels.VadFileName);
        long downloadedTotal = 0;

        downloadedTotal = await VerifiedAssetDownloader.DownloadAndVerifyAsync(
            client,
            new VerifiedAssetRequest(spec.ArchiveUrl, spec.ArchiveName, null, spec.ArchiveSha256, AllowResume: false, BufferSize: 81_920, ProgressReportStrideCap: 1_048_576L),
            archiveFile, 0, spec.TotalBytes,
            bytes => writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, spec.TotalBytes)),
            () => writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, downloadedTotal, spec.TotalBytes)),
            ct).ConfigureAwait(false);

        return await VerifiedAssetDownloader.DownloadAndVerifyAsync(
            client,
            new VerifiedAssetRequest(_assets.VadUrl, SherpaModels.VadFileName, null, _assets.VadSha256, AllowResume: false, BufferSize: 81_920, ProgressReportStrideCap: 1_048_576L),
            vadTempFile, downloadedTotal, spec.TotalBytes,
            bytes => writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, spec.TotalBytes)),
            () => writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, downloadedTotal, spec.TotalBytes)),
            ct).ConfigureAwait(false);
    }

    private async Task ExtractAndSwapAsync(
        InstallTargetSpec spec,
        string archiveFile,
        string extractDir,
        string vadTempFile,
        CancellationToken ct)
    {
        var result = await HostProcess.RunAsync(new HostProcessRequest("tar", ["-xjf", archiveFile, "-C", extractDir]), ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"tar -xjf exited with code {result.ExitCode}: {result.Error.Trim()}");
        }

        var extractedDir = Path.Combine(extractDir, spec.ExtractedDirName);
        if (!File.Exists(Path.Combine(extractedDir, spec.ExpectedModelFileName)))
        {
            throw new InvalidOperationException($"Extracted {spec.Label} archive did not contain {spec.ExtractedDirName}/{spec.ExpectedModelFileName}.");
        }

        if (spec.IsKokoro) { ResetKokoroTts(); } else { ResetSupertonicTts(); }
        MoveExtractedDirectoryWithRollback(extractedDir, spec.TargetDirectory, vadTempFile);
    }

    private void MoveExtractedDirectoryWithRollback(string extractedDir, string targetDirectory, string vadTempFile)
    {
        var backupDir = targetDirectory + ".old-" + _clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (Directory.Exists(targetDirectory)) { Directory.Move(targetDirectory, backupDir); }
        try
        {
            Directory.Move(extractedDir, targetDirectory);
            File.Move(vadTempFile, VadModelFile, overwrite: true);
        }
        catch
        {
            if (!Directory.Exists(targetDirectory) && Directory.Exists(backupDir)) { Directory.Move(backupDir, targetDirectory); }
            throw;
        }

        TryDeleteDirectory(backupDir);
    }

    private static InstallProgress ProgressOf(ModelId id, InstallState state, long bytes, long totalBytes)
        => new(id, state, totalBytes > 0 ? Math.Clamp(bytes * 100.0 / totalBytes, 0.0, 99.0) : 0.0, bytes, totalBytes);

    private void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); } }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete sherpa-onnx directory {Path}.", path);
        }
    }

    private void TryDeleteFile(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); } }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete sherpa-onnx file {Path}.", path);
        }
    }
}
