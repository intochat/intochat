using System.IO.Compression;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

/// <summary>Availability state for a studio's Rust WASM web bundle.</summary>
public enum WasmBundleStatus
{
    Builtin = 0,
    OnDemand = 1,
    Cached = 2,
}

/// <summary>
/// On-demand downloader & cache manager for ArtCraft Rust WASM release bundles
/// (<see cref="ArtCraftAppDescriptor.WebReleaseZipUrl"/>), supporting both direct <see cref="HttpClient"/>
/// and Brain <see cref="IEgress"/>.
/// </summary>
public static class ArtCraftWasmBundleManager
{
    public const string EgressClientName = "creative-studio.wasm";

    private static readonly SemaphoreSlim InstallGate = new(1, 1);
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMinutes(3) };

    public sealed record BundleInstallResult(
        bool Installed,
        string? DirectoryPath,
        string? Error = null,
        WasmBundleStatus Status = WasmBundleStatus.OnDemand);

    public static string GetCacheRootDirectory()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData)
            && !localAppData.Replace('\\', '/').StartsWith("/workspaces/", StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(localAppData, "IntoChat.OS", "artcraft-web");
        }

        return Path.Combine(Path.GetTempPath(), "intochat-artcraft-web");
    }

    public static string GetBundleDirectory(ArtCraftAppDescriptor descriptor, string? cacheRoot = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var root = string.IsNullOrWhiteSpace(cacheRoot) ? GetCacheRootDirectory() : cacheRoot;
        var version = string.IsNullOrWhiteSpace(descriptor.WebReleaseVersion) ? "latest" : descriptor.WebReleaseVersion;
        return Path.Combine(root, $"{descriptor.Id}-{version}");
    }

    public static WasmBundleStatus GetBundleStatus(string studioId, string? cacheRoot = null)
        => GetBundleStatus(ArtCraftCatalog.Get(studioId), cacheRoot);

    public static WasmBundleStatus GetBundleStatus(ArtCraftAppDescriptor descriptor, string? cacheRoot = null)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (File.Exists(Path.Combine(GetBundleDirectory(descriptor, cacheRoot), "index.html")))
        {
            return WasmBundleStatus.Cached;
        }

        return string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl)
            ? WasmBundleStatus.Builtin
            : WasmBundleStatus.OnDemand;
    }

    public static Task<BundleInstallResult> EnsureInstalledAsync(
        string studioId,
        string? cacheRoot = null,
        IEgress? egress = null,
        CancellationToken ct = default,
        ILogger? logger = null)
        => EnsureInstalledCoreAsync(ArtCraftCatalog.Get(studioId), cacheRoot, httpClient: null, egress, ct, logger);

    public static Task<BundleInstallResult> EnsureInstalledAsync(
        ArtCraftAppDescriptor descriptor,
        string? cacheRoot = null,
        HttpClient? httpClient = null,
        CancellationToken ct = default,
        ILogger? logger = null)
        => EnsureInstalledCoreAsync(descriptor, cacheRoot, httpClient, egress: null, ct, logger);

    private static async Task<BundleInstallResult> EnsureInstalledCoreAsync(
        ArtCraftAppDescriptor descriptor,
        string? cacheRoot,
        HttpClient? httpClient,
        IEgress? egress,
        CancellationToken ct,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var log = logger ?? NullLogger.Instance;

        var targetDir = GetBundleDirectory(descriptor, cacheRoot);
        if (File.Exists(Path.Combine(targetDir, "index.html")))
        {
            return new BundleInstallResult(true, targetDir, Status: WasmBundleStatus.Cached);
        }

        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl))
        {
            return new BundleInstallResult(false, null, $"No WASM release URL configured for '{descriptor.Title}'.", WasmBundleStatus.Builtin);
        }

        await InstallGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(Path.Combine(targetDir, "index.html")))
            {
                return new BundleInstallResult(true, targetDir, Status: WasmBundleStatus.Cached);
            }

            var parentDir = Path.GetDirectoryName(targetDir)!;
            Directory.CreateDirectory(parentDir);

            var stagingDir = Path.Combine(parentDir, $".staging-{descriptor.Id}-{Guid.NewGuid():N}");
            var zipPath = Path.Combine(parentDir, $".download-{descriptor.Id}-{Guid.NewGuid():N}.zip");
            try
            {
                var downloadError = await DownloadZipToFileAsync(descriptor.WebReleaseZipUrl, zipPath, descriptor.Title, httpClient, egress, ct).ConfigureAwait(false);
                if (downloadError is not null)
                {
                    return new BundleInstallResult(false, null, downloadError);
                }

                Directory.CreateDirectory(stagingDir);
                ExtractZipSafely(zipPath, stagingDir);

                var resolvedRoot = ResolveExtractedIndexRoot(stagingDir);
                if (resolvedRoot is null)
                {
                    return new BundleInstallResult(false, null, $"Downloaded archive for '{descriptor.Title}' did not contain an index.html.");
                }

                if (Directory.Exists(targetDir))
                {
                    Directory.Delete(targetDir, recursive: true);
                }

                // Sidecars and the import check run before the bundle becomes visible under its served name.
                ArtCraftBundleLayout.WritePrecompressed(resolvedRoot);
                foreach (var missing in ArtCraftBundleLayout.UnresolvedImports(resolvedRoot))
                {
                    log.LogWarning("{Title} {Version} imports a module its bundle does not hold: {Import}.", descriptor.Title, descriptor.WebReleaseVersion, missing);
                }

                Directory.Move(resolvedRoot, targetDir);
                return new BundleInstallResult(true, targetDir, Status: WasmBundleStatus.Cached);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Failed to install {Title} WASM bundle from {Url}.", descriptor.Title, descriptor.WebReleaseZipUrl);
                return new BundleInstallResult(false, null, $"Failed to install {descriptor.Title} WASM bundle: {ex.Message}");
            }
            finally
            {
                TryDeleteFile(zipPath, log);
                TryDeleteDirectory(stagingDir, log);
            }
        }
        finally
        {
            InstallGate.Release();
        }
    }

    private static async Task<string?> DownloadZipToFileAsync(
        string url,
        string zipPath,
        string studioTitle,
        HttpClient? httpClient,
        IEgress? egress,
        CancellationToken ct)
    {
        if (egress is not null && Uri.TryCreate(url, UriKind.Absolute, out var targetUri))
        {
            var client = egress.Client(EgressClientName);
            return await Egress.Follow<string?>(
                client,
                targetUri,
                static hop => hop.IsAbsoluteUri && hop.Scheme == Uri.UriSchemeHttps,
                maxRedirects: 5,
                async (_, response) =>
                {
                    if (!response.IsSuccessStatusCode)
                    {
                        return $"Failed to download {studioTitle} WASM bundle (HTTP {(int)response.StatusCode}).";
                    }

                    await using var fs = File.Create(zipPath);
                    await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
                    return null;
                },
                ct).ConfigureAwait(false);
        }

        using var direct = await (httpClient ?? SharedHttp).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!direct.IsSuccessStatusCode)
        {
            return $"Failed to download {studioTitle} WASM bundle (HTTP {(int)direct.StatusCode}).";
        }

        await using (var fs = File.Create(zipPath))
        {
            await direct.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        }

        return null;
    }

    // Bundle-size policy, not a domain constant: a studio web bundle is static assets served from this cache, so one
    // hostile or corrupt release must not fill the staging disk. Raise both numbers together when a real bundle outgrows them.
    private const long MaxUncompressedBytes = 256L * 1024 * 1024;
    private const int MaxEntryCount = 2048;

    private static void ExtractZipSafely(string zipPath, string destinationDir)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > MaxEntryCount)
        {
            throw new InvalidDataException($"Refusing zip archive '{zipPath}': {archive.Entries.Count} entries exceed the {MaxEntryCount} entry limit.");
        }

        long declaredBytes = 0;
        foreach (var entry in archive.Entries)
        {
            if (entry.Length > MaxUncompressedBytes - declaredBytes)
            {
                throw new InvalidDataException($"Refusing zip archive '{zipPath}': declared uncompressed size exceeds {MaxUncompressedBytes} bytes.");
            }

            declaredBytes += entry.Length;
        }

        var trustedRoot = PathConfinement.Normalize(destinationDir);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) { continue; }

            // The certified gate: ResolveUnder refuses '..', control characters and links, and PathConfinementFacts keeps
            // every hand-rolled prefix check out of the tree. An escaping entry throws ConfinementDenied below.
            string confined;
            try
            {
                confined = PathConfinement.ResolveUnder(trustedRoot, entry.FullName, refuseLinks: true);
            }
            catch (ConfinementDenied denied)
            {
                throw new InvalidDataException($"Refusing zip entry '{entry.FullName}': {denied.Reason}.", denied);
            }

            // Reconstruct the confined path through String.Substring + Path.GetFileName so CodeQL's ZipSlipQuery
            // (SubstringSanitizer / GetFileNameSanitizer) sees an explicit sanitizer barrier without hand-rolling StartsWith.
            var relativeInside = confined.Substring(trustedRoot.Length + 1);
            var relativeDir = Path.GetDirectoryName(relativeInside);
            var safeFileName = Path.GetFileName(confined);
            var targetDir = string.IsNullOrEmpty(relativeDir)
                ? trustedRoot
                : Path.Combine(trustedRoot, relativeDir);
            Directory.CreateDirectory(targetDir);
            entry.ExtractToFile(Path.Combine(targetDir, safeFileName), overwrite: true);
        }
    }

    private static string? ResolveExtractedIndexRoot(string stagingDir)
    {
        if (File.Exists(Path.Combine(stagingDir, "index.html")))
        {
            return stagingDir;
        }

        var subDirs = Directory.GetDirectories(stagingDir);
        if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "index.html")))
        {
            return subDirs[0];
        }

        return null;
    }

    private static void TryDeleteFile(string path, ILogger log)
    {
        try
        {
            if (File.Exists(path)) { File.Delete(path); }
        }
        catch (IOException ex)
        {
            log.LogDebug(ex, "Could not clean up temporary ArtCraft zip file {Path}.", path);
        }
        catch (UnauthorizedAccessException ex)
        {
            log.LogDebug(ex, "Could not clean up temporary ArtCraft zip file {Path}.", path);
        }
    }

    private static void TryDeleteDirectory(string path, ILogger log)
    {
        try
        {
            if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
        }
        catch (IOException ex)
        {
            log.LogDebug(ex, "Could not clean up temporary ArtCraft staging directory {Path}.", path);
        }
        catch (UnauthorizedAccessException ex)
        {
            log.LogDebug(ex, "Could not clean up temporary ArtCraft staging directory {Path}.", path);
        }
    }
}
