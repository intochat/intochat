using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed record VfsProjectionReport(
    string ProjectedFolder,
    int ExportedToUserFolderCount,
    int ImportedFromUserFolderCount,
    int SkippedSecretOrHiddenCount,
    int DeletedCount = 0);

internal sealed record VfsSyncedFileRecord(long LastWriteTimeUtcTicks, long Length);

internal sealed class VfsProjectionSyncState
{
    public Dictionary<string, VfsSyncedFileRecord> SyncedFiles { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, long> Tombstones { get; set; } = new(StringComparer.Ordinal);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(VfsSyncedFileRecord))]
[JsonSerializable(typeof(VfsProjectionSyncState))]
internal sealed partial class VfsProjectionSyncJsonContext : JsonSerializerContext;

internal static class LocalVfsSyncStateHelper
{
    public const string SyncStateFileName = ".intochat-vfs-sync.json";
    private const int StreamBufferSize = 81920;

    public static (Dictionary<string, FileInfo> Files, int Skipped) ScanAllowedFiles(string root, CancellationToken ct)
    {
        var files = new Dictionary<string, FileInfo>(StringComparer.Ordinal);
        var skipped = 0;
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
        {
            ct.ThrowIfCancellationRequested();
            var rel = ConfinedDiskStorage.Relative(root, file.FullName);
            if (string.Equals(rel, SyncStateFileName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!LocalVfsProjectionService.IsAllowedRelativePath(rel))
            {
                skipped++;
                continue;
            }

            files[rel] = file;
        }

        return (files, skipped);
    }

    public static async Task<bool> FilesHaveEqualSha256Async(string leftPath, string rightPath, CancellationToken ct)
    {
        var leftHash = await ComputeFileSha256Async(leftPath, ct).ConfigureAwait(false);
        var rightHash = await ComputeFileSha256Async(rightPath, ct).ConfigureAwait(false);
        return CryptographicOperations.FixedTimeEquals(leftHash, rightHash);
    }

    public static async Task<byte[]> ComputeFileSha256Async(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, StreamBufferSize, useAsync: true);
        return await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
    }

    public static async Task CopyFileAtomicStreamingAsync(string sourcePath, string targetPath, DateTime lastWriteTimeUtc, CancellationToken ct)
    {
        _ = Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var stage = targetPath + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
        try
        {
            await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, StreamBufferSize, useAsync: true))
            await using (var dst = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, StreamBufferSize, useAsync: true))
            {
                await src.CopyToAsync(dst, StreamBufferSize, ct).ConfigureAwait(false);
            }

            File.Move(stage, targetPath, overwrite: true);
            File.SetLastWriteTimeUtc(targetPath, lastWriteTimeUtc);
        }
        catch
        {
            DeleteFileIfExists(stage);
            throw;
        }
    }

    public static void DeleteFileIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning($"Failed deleting '{path}': {ex.Message}");
        }
    }

    public static async Task<VfsProjectionSyncState> LoadSyncStateAsync(string statePath, CancellationToken ct)
    {
        if (!File.Exists(statePath))
        {
            return new VfsProjectionSyncState();
        }

        try
        {
            await using var stream = new FileStream(statePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, useAsync: true);
            return await JsonSerializer.DeserializeAsync(stream, VfsProjectionSyncJsonContext.Default.VfsProjectionSyncState, ct).ConfigureAwait(false)
                ?? new VfsProjectionSyncState();
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new VfsProjectionSyncState();
        }
    }

    public static async Task SaveSyncStateAsync(string statePath, VfsProjectionSyncState state, CancellationToken ct)
    {
        var stage = statePath + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
        try
        {
            await using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, state, VfsProjectionSyncJsonContext.Default.VfsProjectionSyncState, ct).ConfigureAwait(false);
            }

            File.Move(stage, statePath, overwrite: true);
        }
        catch
        {
            DeleteFileIfExists(stage);
            throw;
        }
    }
}
