using System.Threading.Channels;
using IntoChat.Modules.AI.Models;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.Devices.Runtimes.LlamaCpp;

internal sealed partial class LlamaCppRuntime
{
    private async Task RunInstallAsync(ModelId id, LlamaCppModelSpec spec, ChannelWriter<InstallProgress> writer, CancellationToken ct)
    {
        var binPkg = _binarySelector(ReadHardware());
        var needBinary = !IsBinaryInstalled(binPkg);
        var totalBytes = spec.TotalBytes + (needBinary ? binPkg.TotalBytes : 0L);
        Directory.CreateDirectory(ModelDirectory);
        Directory.CreateDirectory(BinaryDirectory);
        long completedBytes = 0;

        try
        {
            writer.TryWrite(new InstallProgress(id, InstallState.Downloading, 0, 0, totalBytes));
            var client = _egress.Client(DownloadHttpClientName);
            if (needBinary) { completedBytes = await InstallBinaryAsync(id, client, binPkg, completedBytes, totalBytes, writer, ct).ConfigureAwait(false); }
            completedBytes = await InstallModelFilesAsync(id, client, spec, completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
            writer.TryWrite(new InstallProgress(id, InstallState.Ready, 100, totalBytes, totalBytes));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or TimeoutException)
        {
            _logger.LogWarning(error, "Failed installing {Model} for llama.cpp.", id.Value);
            writer.TryWrite(new InstallProgress(id, InstallState.Failed, 0, completedBytes, totalBytes, $"Install failed: {error.Message}"));
        }
        finally { writer.TryComplete(); }
    }

    private async Task<long> InstallBinaryAsync(
        ModelId id,
        HttpClient client,
        LlamaCppBinaryPackage binPkg,
        long completedBytes,
        long totalBytes,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        var binTargetDir = GetBinaryVersionDirectory(binPkg);
        var binStaging = Path.Combine(BinaryDirectory, ".staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(binStaging);
        try
        {
            var primaryFile = Path.Combine(binStaging, binPkg.PrimaryArchive.FileName);
            completedBytes = await DownloadFileAssetAsync(id, client, binPkg.PrimaryArchive, primaryFile, completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
            var companionFile = await DownloadOptionalCompanionAsync(id, client, binPkg.CompanionArchive, binStaging, completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
            completedBytes += binPkg.CompanionArchive?.Bytes ?? 0L;
            var extractDir = Path.Combine(binStaging, "extract");
            await LlamaCppProcessHost.ExtractArchiveAsync(primaryFile, extractDir, ct).ConfigureAwait(false);
            if (companionFile is not null) { await LlamaCppProcessHost.ExtractArchiveAsync(companionFile, extractDir, ct).ConfigureAwait(false); }

            var exeFound = FindExecutable(extractDir, binPkg.ExecutableRelativePath)
                ?? throw new InvalidOperationException($"llama.cpp archive did not contain '{binPkg.ExecutableRelativePath}'.");
            EnsureExecutablePermissions(exeFound);
            MoveExtractedBinary(Path.GetDirectoryName(exeFound)!, binTargetDir);
            return completedBytes;
        }
        finally { TryDeleteDirectory(binStaging); }
    }

    private async Task<string?> DownloadOptionalCompanionAsync(
        ModelId id,
        HttpClient client,
        LlamaCppAssetFile? companion,
        string stagingDir,
        long completedBytes,
        long totalBytes,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        if (companion is null) { return null; }
        var companionFile = Path.Combine(stagingDir, companion.FileName);
        _ = await DownloadFileAssetAsync(id, client, companion, companionFile, completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
        return companionFile;
    }

    private async Task<long> InstallModelFilesAsync(
        ModelId id,
        HttpClient client,
        LlamaCppModelSpec spec,
        long completedBytes,
        long totalBytes,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        var modelDir = GetModelFolder(spec);
        Directory.CreateDirectory(modelDir);
        completedBytes = await EnsureAssetPresentAsync(id, client, spec.Weights, Path.Combine(modelDir, spec.Weights.FileName), completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
        if (spec.Mmproj is { } mmproj)
        {
            completedBytes = await EnsureAssetPresentAsync(id, client, mmproj, Path.Combine(modelDir, mmproj.FileName), completedBytes, totalBytes, writer, ct).ConfigureAwait(false);
        }

        return completedBytes;
    }

    private static Task<long> DownloadFileAssetAsync(
        ModelId id,
        HttpClient client,
        LlamaCppAssetFile asset,
        string destination,
        long baseBytes,
        long totalBytes,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
        => VerifiedAssetDownloader.DownloadAndVerifyAsync(
            client,
            new VerifiedAssetRequest(asset.Url, asset.FileName, asset.Bytes, asset.Sha256),
            destination,
            baseBytes,
            totalBytes,
            bytes => writer.TryWrite(ProgressOf(id, InstallState.Downloading, bytes, totalBytes)),
            () => writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, baseBytes + asset.Bytes, totalBytes)),
            ct);

    private static async Task<long> EnsureAssetPresentAsync(
        ModelId id,
        HttpClient client,
        LlamaCppAssetFile asset,
        string finalPath,
        long baseBytes,
        long totalBytes,
        ChannelWriter<InstallProgress> writer,
        CancellationToken ct)
    {
        if (File.Exists(finalPath) && new FileInfo(finalPath).Length == asset.Bytes)
        {
            writer.TryWrite(new InstallProgress(id, InstallState.Verifying, 99, baseBytes, totalBytes));
            if (string.IsNullOrWhiteSpace(asset.Sha256)
                || string.Equals(await VerifiedAssetDownloader.ComputeSha256Async(finalPath, 262_144, ct).ConfigureAwait(false), asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                var updated = baseBytes + asset.Bytes;
                writer.TryWrite(ProgressOf(id, InstallState.Downloading, updated, totalBytes));
                return updated;
            }

            File.Delete(finalPath);
        }

        var partPath = finalPath + ".part";
        var afterDownload = await DownloadFileAssetAsync(id, client, asset, partPath, baseBytes, totalBytes, writer, ct).ConfigureAwait(false);
        File.Move(partPath, finalPath, overwrite: true);
        return afterDownload;
    }

    private static string? FindExecutable(string rootDir, string fileName)
    {
        var direct = Path.Combine(rootDir, fileName);
        return File.Exists(direct) ? direct : Directory.EnumerateFiles(rootDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
    }

    private static void EnsureExecutablePermissions(string exeFound)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                exeFound,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private void MoveExtractedBinary(string extractedRoot, string binTargetDir)
    {
        if (Directory.Exists(binTargetDir)) { TryDeleteDirectory(binTargetDir); }
        Directory.CreateDirectory(Path.GetDirectoryName(binTargetDir)!);
        Directory.Move(extractedRoot, binTargetDir);
    }

    private static InstallProgress ProgressOf(ModelId id, InstallState state, long bytes, long totalBytes)
        => new(id, state, totalBytes > 0 ? Math.Clamp(bytes * 100.0 / totalBytes, 0.0, 99.0) : 0.0, bytes, totalBytes);

    private void TryDeleteDirectory(string path)
    {
        try { if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); } }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(error, "Could not delete llama.cpp directory {Path}.", path);
        }
    }
}
