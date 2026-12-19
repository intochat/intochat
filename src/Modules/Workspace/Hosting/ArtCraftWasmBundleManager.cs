using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Modules.ArtCraft;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Apps;

public enum WasmBundleStatus
{
    Builtin = 0,
    OnDemand = 1,
    Cached = 2,
}

public static partial class ArtCraftWasmBundleManager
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
        return !string.IsNullOrWhiteSpace(localAppData)
            && !localAppData.Replace('\\', '/').StartsWith("/workspaces/", StringComparison.OrdinalIgnoreCase)
            ? Path.Combine(localAppData, "IntoChat.OS", "artcraft-web")
            : Path.Combine(Path.GetTempPath(), "intochat-artcraft-web");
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
        if (File.Exists(Path.Combine(GetBundleDirectory(descriptor, cacheRoot), "index.html"))) { return WasmBundleStatus.Cached; }
        return string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl) ? WasmBundleStatus.Builtin : WasmBundleStatus.OnDemand;
    }

    public static Task<BundleInstallResult> EnsureInstalledAsync(
        string studioId, string? cacheRoot = null, IEgress? egress = null, CancellationToken ct = default, ILogger? logger = null)
        => EnsureInstalledCoreAsync(ArtCraftCatalog.Get(studioId), cacheRoot, httpClient: null, egress, ct, logger);

    public static Task<BundleInstallResult> EnsureInstalledAsync(
        ArtCraftAppDescriptor descriptor, string? cacheRoot = null, HttpClient? httpClient = null, CancellationToken ct = default, ILogger? logger = null)
        => EnsureInstalledCoreAsync(descriptor, cacheRoot, httpClient, egress: null, ct, logger);

    private static async Task<BundleInstallResult> EnsureInstalledCoreAsync(
        ArtCraftAppDescriptor descriptor, string? cacheRoot, HttpClient? httpClient, IEgress? egress, CancellationToken ct, ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        var log = logger ?? NullLogger.Instance;
        var targetDir = GetBundleDirectory(descriptor, cacheRoot);
        if (File.Exists(Path.Combine(targetDir, "index.html"))) { return new(true, targetDir, Status: WasmBundleStatus.Cached); }
        if (string.IsNullOrWhiteSpace(descriptor.WebReleaseZipUrl))
        {
            return new(false, null, $"No WASM release URL configured for '{descriptor.Title}'.", WasmBundleStatus.Builtin);
        }

        await InstallGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return File.Exists(Path.Combine(targetDir, "index.html"))
                ? new(true, targetDir, Status: WasmBundleStatus.Cached)
                : await InstallUnlockedAsync(descriptor, targetDir, httpClient, egress, log, ct).ConfigureAwait(false);
        }
        finally { InstallGate.Release(); }
    }

    private static async Task<BundleInstallResult> InstallUnlockedAsync(
        ArtCraftAppDescriptor descriptor, string targetDir, HttpClient? httpClient, IEgress? egress, ILogger log, CancellationToken ct)
    {
        var parentDir = Path.GetDirectoryName(targetDir)!;
        Directory.CreateDirectory(parentDir);
        var stagingDir = Path.Combine(parentDir, $".staging-{descriptor.Id}-{Guid.NewGuid():N}");
        var zipPath = Path.Combine(parentDir, $".download-{descriptor.Id}-{Guid.NewGuid():N}.zip");
        try
        {
            var downloadError = await DownloadZipToFileAsync(descriptor.WebReleaseZipUrl!, zipPath, descriptor.Title, httpClient, egress, ct).ConfigureAwait(false);
            return downloadError is not null
                ? new(false, null, downloadError)
                : FinalizeExtractedBundle(descriptor, zipPath, stagingDir, targetDir, log);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogInstallFailed(log, ex, descriptor.Title, descriptor.WebReleaseZipUrl!);
            return new(false, null, $"Failed to install {descriptor.Title} WASM bundle: {ex.Message}");
        }
        finally
        {
            TryDeletePath(zipPath, isDirectory: false, log);
            TryDeletePath(stagingDir, isDirectory: true, log);
        }
    }

    private static BundleInstallResult FinalizeExtractedBundle(
        ArtCraftAppDescriptor descriptor, string zipPath, string stagingDir, string targetDir, ILogger log)
    {
        Directory.CreateDirectory(stagingDir);
        SafeZipBundleReader.ExtractToDirectory(zipPath, stagingDir);
        var resolvedRoot = ResolveExtractedIndexRoot(stagingDir);
        if (resolvedRoot is null) { return new(false, null, $"Downloaded archive for '{descriptor.Title}' did not contain an index.html."); }
        if (Directory.Exists(targetDir)) { Directory.Delete(targetDir, recursive: true); }
        ArtCraftBundleLayout.WritePrecompressed(resolvedRoot);
        foreach (var missing in ArtCraftBundleLayout.UnresolvedImports(resolvedRoot))
        {
            LogUnresolvedImport(log, descriptor.Title, descriptor.WebReleaseVersion ?? string.Empty, missing);
        }
        Directory.Move(resolvedRoot, targetDir);
        return new(true, targetDir, Status: WasmBundleStatus.Cached);
    }

    private static async Task<string?> DownloadZipToFileAsync(
        string url, string zipPath, string studioTitle, HttpClient? httpClient, IEgress? egress, CancellationToken ct)
    {
        if (egress is not null && Uri.TryCreate(url, UriKind.Absolute, out var targetUri))
        {
            return await Egress.Follow<string?>(
                egress.Client(EgressClientName), targetUri, static hop => hop.IsAbsoluteUri && hop.Scheme == Uri.UriSchemeHttps,
                maxRedirects: 5, (_, response) => WriteResponseToZipAsync(response, zipPath, studioTitle, ct), ct).ConfigureAwait(false);
        }
        using var direct = await (httpClient ?? SharedHttp).GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        return await WriteResponseToZipAsync(direct, zipPath, studioTitle, ct).ConfigureAwait(false);
    }

    private static async Task<string?> WriteResponseToZipAsync(HttpResponseMessage response, string zipPath, string studioTitle, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) { return $"Failed to download {studioTitle} WASM bundle (HTTP {(int)response.StatusCode})."; }
        await using var fs = File.Create(zipPath);
        await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        return null;
    }

    private static string? ResolveExtractedIndexRoot(string stagingDir)
    {
        if (File.Exists(Path.Combine(stagingDir, "index.html"))) { return stagingDir; }
        var subDirs = Directory.GetDirectories(stagingDir);
        return subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "index.html")) ? subDirs[0] : null;
    }

    private static void TryDeletePath(string path, bool isDirectory, ILogger log)
    {
        try
        {
            if (isDirectory) { if (Directory.Exists(path)) { Directory.Delete(path, recursive: true); } }
            else if (File.Exists(path)) { File.Delete(path); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogCleanupSkipped(log, ex, path);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to install {Title} WASM bundle from {Url}.")]
    private static partial void LogInstallFailed(ILogger logger, Exception error, string title, string url);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Title} {Version} imports a module its bundle does not hold: {Import}.")]
    private static partial void LogUnresolvedImport(ILogger logger, string title, string version, string import);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Could not clean up temporary ArtCraft path {Path}.")]
    private static partial void LogCleanupSkipped(ILogger logger, Exception error, string path);
}
