using System.IO.Compression;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;

namespace IntoChat.CreativeStudio;

/// <summary>Result of inspecting or installing an on-demand ArtCraft WASM release bundle.</summary>
public sealed record WasmBundleInstallResult(
    bool Installed,
    WasmBundleStatus Status,
    string? DirectoryPath,
    string? Error = null);

/// <summary>
/// On-demand WASM bundle metadata and downloader over <see cref="IEgress"/> so the base OS image carries zero ArtCraft WASM bloat.
/// </summary>
public static class ArtCraftWasmBundleManager
{
    public const string EgressClientName = "creative-studio.wasm";

    private static readonly ILogger Log = OsConsoleLog.For(typeof(ArtCraftWasmBundleManager));
    private static readonly SemaphoreSlim InstallGate = new(1, 1);

    public static string GetCacheRootDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return !string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(localAppData, "IntoChat.OS", "artcraft-web")
            : Path.Combine(Path.GetTempPath(), "intochat-artcraft-web");
    }

    public static string GetBundleDirectory(string studioId, string? cacheRoot = null)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var root = string.IsNullOrWhiteSpace(cacheRoot) ? GetCacheRootDirectory() : cacheRoot;
        var version = string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion) ? "latest" : descriptor.WebReleaseVersion;
        return Path.Combine(root, $"{descriptor.Id}-{version}");
    }

    public static WasmBundleStatus GetBundleStatus(string studioId, string? cacheRoot = null)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var bundleDir = GetBundleDirectory(descriptor.Id, cacheRoot);
        if (File.Exists(Path.Combine(bundleDir, "index.html")))
        {
            return WasmBundleStatus.Cached;
        }

        return string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)
            ? WasmBundleStatus.Builtin
            : WasmBundleStatus.OnDemand;
    }

    public static async Task<WasmBundleInstallResult> EnsureInstalledAsync(
        string studioId,
        string? cacheRoot = null,
        IEgress? egress = null,
        CancellationToken ct = default)
    {
        var descriptor = ArtCraftCatalog.Get(studioId);
        var targetDir = GetBundleDirectory(descriptor.Id, cacheRoot);
        if (File.Exists(Path.Combine(targetDir, "index.html")))
        {
            return new WasmBundleInstallResult(true, WasmBundleStatus.Cached, targetDir);
        }

        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl))
        {
            return new WasmBundleInstallResult(
                true,
                WasmBundleStatus.Builtin,
                null,
                $"{descriptor.Title} runs with the built-in kernel studio shell.");
        }

        await InstallGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(Path.Combine(targetDir, "index.html")))
            {
                return new WasmBundleInstallResult(true, WasmBundleStatus.Cached, targetDir);
            }

            var parentDir = Path.GetDirectoryName(targetDir)!;
            Directory.CreateDirectory(parentDir);

            var stagingDir = Path.Combine(parentDir, $".staging-{descriptor.Id}-{Guid.NewGuid():N}");
            var zipPath = Path.Combine(parentDir, $".download-{descriptor.Id}-{Guid.NewGuid():N}.zip");
            try
            {
                var activeEgress = egress ?? Egress.PublicOnly;
                using var client = activeEgress.Client(EgressClientName);
                using var response = await client.GetAsync(descriptor.WebReleaseZipUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return new WasmBundleInstallResult(
                        false,
                        WasmBundleStatus.OnDemand,
                        null,
                        $"Failed to download {descriptor.Title} WASM bundle (HTTP {(int)response.StatusCode}).");
                }

                await using (var fs = File.Create(zipPath))
                {
                    await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
                }

                Directory.CreateDirectory(stagingDir);
                ExtractZipSafely(zipPath, stagingDir);

                var resolvedRoot = ResolveExtractedIndexRoot(stagingDir);
                if (resolvedRoot is null)
                {
                    return new WasmBundleInstallResult(
                        false,
                        WasmBundleStatus.OnDemand,
                        null,
                        $"Downloaded archive for '{descriptor.Title}' did not contain an index.html.");
                }

                if (Directory.Exists(targetDir))
                {
                    Directory.Delete(targetDir, recursive: true);
                }

                Directory.Move(resolvedRoot, targetDir);
                return new WasmBundleInstallResult(true, WasmBundleStatus.Cached, targetDir);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogWarning(ex, "Failed to install {Title} WASM bundle from {Url}.", descriptor.Title, descriptor.WebReleaseZipUrl);
                return new WasmBundleInstallResult(false, WasmBundleStatus.OnDemand, null, $"Failed to install {descriptor.Title} WASM bundle: {ex.Message}");
            }
            finally
            {
                TryDeleteFile(zipPath);
                TryDeleteDirectory(stagingDir);
            }
        }
        finally
        {
            InstallGate.Release();
        }
    }

    private static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        var fullDest = Path.GetFullPath(destinationDir);
        if (!fullDest.EndsWith(Path.DirectorySeparatorChar))
        {
            fullDest += Path.DirectorySeparatorChar;
        }

        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) { continue; }
            var candidate = Path.GetFullPath(Path.Combine(fullDest, entry.FullName));
            if (!candidate.StartsWith(fullDest, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Refusing path-traversal zip entry '{entry.FullName}'.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(candidate)!);
            entry.ExtractToFile(candidate, overwrite: true);
        }
    }

    private static string? ResolveExtractedIndexRoot(string stagingDir)
    {
        if (File.Exists(Path.Combine(stagingDir, "index.html")))
        {
            return stagingDir;
        }

        var subDirs = Directory.GetDirectories(stagingDir);
        return subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "index.html"))
            ? subDirs[0]
            : null;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.LogDebug(ex, "Could not clean up temporary ArtCraft zip file {Path}.", path);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.LogDebug(ex, "Could not clean up temporary ArtCraft staging directory {Path}.", path);
        }
    }
}
