using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.Tools;
using IntoChat.Software;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Provisioning.Software;

public sealed class SoftwareWebBundleOptions
{
    public string? CacheRoot { get; set; }
    public Dictionary<string, string>? LocalDirectories { get; set; }
    public TimeSpan FailureRetryCooldown { get; set; } = TimeSpan.FromMinutes(5);
    public bool AllowRemoteDownloadInDevelopment { get; set; }
}

public sealed partial class LocalSoftwareWebBundleHost(
    IEgress egress,
    IOptions<SoftwareWebBundleOptions> options,
    ILogger<LocalSoftwareWebBundleHost> logger,
    IHostEnvironment? hostEnvironment = null,
    TimeProvider? timeProvider = null) : ISoftwareWebBundleHost
{
    public const string EgressClientName = "software.web-bundles";

    private readonly ConcurrentDictionary<SoftwareId, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<SoftwareId, DateTimeOffset> _retryAfter = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public async Task<string?> ReadIndexHtmlAsync(SoftwareDescriptor software, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(software);
        var dir = await EnsureInstalledAsync(software, ct).ConfigureAwait(false);
        if (dir is null) { return null; }
        var indexPath = Path.Combine(dir, "index.html");
        return File.Exists(indexPath) ? await File.ReadAllTextAsync(indexPath, Encoding.UTF8, ct).ConfigureAwait(false) : null;
    }

    public async Task<SoftwareWebAsset?> OpenAssetAsync(
        SoftwareDescriptor software,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(software);
        var dir = await EnsureInstalledAsync(software, ct).ConfigureAwait(false);
        if (dir is null) { return null; }
        var resolved = ResolveSafePath(dir, assetPath);
        if (resolved is null) { return null; }
        if (TryOpenSidecar(resolved, acceptEncoding) is { } sidecar) { return sidecar; }
        return new SoftwareWebAsset(File.OpenRead(resolved));
    }

    public string GetBundleDirectory(SoftwareDescriptor software)
    {
        ArgumentNullException.ThrowIfNull(software);
        var root = !string.IsNullOrWhiteSpace(options.Value.CacheRoot)
            ? options.Value.CacheRoot
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat", "software");
        return Path.Combine(root, software.Id.Owner, software.Id.Name, software.Version, "web");
    }

    private async Task<string?> EnsureInstalledAsync(SoftwareDescriptor software, CancellationToken ct)
    {
        if (TryResolveLocalDirectory(software) is { } localDir) { return localDir; }
        var bundle = software.Hosting?.WebBundle;
        if (bundle is null || string.IsNullOrWhiteSpace(bundle.ReleaseZipUrl)) { return null; }
        var targetDir = GetBundleDirectory(software);
        if (File.Exists(Path.Combine(targetDir, "index.html"))) { return targetDir; }
        if (hostEnvironment?.IsDevelopment() == true && !options.Value.AllowRemoteDownloadInDevelopment) { return null; }
        if (_retryAfter.TryGetValue(software.Id, out var retryAt) && _time.GetUtcNow() < retryAt) { return null; }

        var gate = _gates.GetOrAdd(software.Id, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(Path.Combine(targetDir, "index.html"))) { return targetDir; }
            if (_retryAfter.TryGetValue(software.Id, out retryAt) && _time.GetUtcNow() < retryAt) { return null; }
            var installed = await DownloadVerifyAndExtractAsync(software, bundle, targetDir, ct).ConfigureAwait(false);
            if (installed is not null)
            {
                _retryAfter.TryRemove(software.Id, out _);
                return installed;
            }

            var cooldown = options.Value.FailureRetryCooldown;
            if (cooldown > TimeSpan.Zero)
            {
                _retryAfter[software.Id] = _time.GetUtcNow() + cooldown;
            }

            return null;
        }
        finally { gate.Release(); }
    }

    private string? TryResolveLocalDirectory(SoftwareDescriptor software)
    {
        if (options.Value.LocalDirectories is { Count: > 0 } localDirs)
        {
            foreach (var (key, dir) in localDirs)
            {
                if (string.Equals(key, software.Id.FullName, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(dir)
                    && File.Exists(Path.Combine(dir, "index.html")))
                {
                    return dir;
                }
            }
        }

        if (!string.Equals(software.Id.FullName, "intochat/ui", StringComparison.OrdinalIgnoreCase)) { return null; }
        return ProbeRelativeBundle(hostEnvironment?.ContentRootPath)
            ?? ProbeRelativeBundle(Directory.GetCurrentDirectory())
            ?? ProbeRelativeBundle(AppContext.BaseDirectory);
    }

    private static string? ProbeRelativeBundle(string? startDir)
    {
        if (string.IsNullOrWhiteSpace(startDir)) { return null; }
        var current = new DirectoryInfo(startDir);
        for (var depth = 0; depth <= 6 && current is not null; depth++, current = current.Parent)
        {
            var candidate = Path.Combine(current.FullName, "ui", "build", "web");
            if (File.Exists(Path.Combine(candidate, "index.html"))) { return candidate; }
        }
        return null;
    }

    private async Task<string?> DownloadVerifyAndExtractAsync(
        SoftwareDescriptor software, SoftwareWebBundle bundle, string targetDir, CancellationToken ct)
    {
        if (!Uri.TryCreate(bundle.ReleaseZipUrl, UriKind.Absolute, out var uri)) { return null; }
        var parentDir = Path.GetDirectoryName(targetDir)!;
        Directory.CreateDirectory(parentDir);
        var zipPath = Path.Combine(parentDir, $".download-{software.Id.Name}-{Guid.NewGuid():N}.zip");
        var stagingDir = Path.Combine(parentDir, $".staging-{software.Id.Name}-{Guid.NewGuid():N}");
        try
        {
            var downloaded = await Egress.Follow<bool>(
                egress.Client(EgressClientName),
                uri,
                static hop => hop.IsAbsoluteUri && hop.Scheme == Uri.UriSchemeHttps,
                maxRedirects: 5,
                (_, response) => WriteZipAsync(response, zipPath, ct),
                ct).ConfigureAwait(false);
            if (!downloaded) { return null; }
            if (!VerifySha256(zipPath, bundle.Sha256)) { return null; }
            Directory.CreateDirectory(stagingDir);
            ZipFile.ExtractToDirectory(zipPath, stagingDir, overwriteFiles: true);
            var root = ResolveExtractedRoot(stagingDir);
            if (root is null) { return null; }
            if (Directory.Exists(targetDir)) { Directory.Delete(targetDir, recursive: true); }
            Directory.Move(root, targetDir);
            return targetDir;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogInstallFailed(logger, ex, software.Id.FullName, bundle.ReleaseZipUrl);
            return null;
        }
        finally
        {
            TryDelete(zipPath, isDirectory: false);
            TryDelete(stagingDir, isDirectory: true);
        }
    }

    private static async Task<bool> WriteZipAsync(HttpResponseMessage response, string zipPath, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) { return false; }
        await using var fs = File.Create(zipPath);
        await response.Content.CopyToAsync(fs, ct).ConfigureAwait(false);
        return true;
    }

    private static bool VerifySha256(string filePath, string? expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256)) { return true; }
        using var fs = File.OpenRead(filePath);
        var actual = Convert.ToHexString(SHA256.HashData(fs));
        return string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static string? ResolveExtractedRoot(string stagingDir)
    {
        if (File.Exists(Path.Combine(stagingDir, "index.html"))) { return stagingDir; }
        var subDirs = Directory.GetDirectories(stagingDir);
        return subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "index.html")) ? subDirs[0] : null;
    }

    private static string? ResolveSafePath(string rootDir, string assetPath)
    {
        var relative = assetPath.Replace('\\', '/').TrimStart('/');
        if (relative.Length == 0) { return null; }
        try
        {
            var candidate = PathConfinement.ResolveUnder(rootDir, relative, refuseLinks: true);
            return File.Exists(candidate) ? candidate : null;
        }
        catch (ConfinementDenied)
        {
            return null;
        }
    }

    private static SoftwareWebAsset? TryOpenSidecar(string file, string? acceptEncoding)
    {
        if (string.IsNullOrWhiteSpace(acceptEncoding)) { return null; }
        if (AcceptsEncoding(acceptEncoding, "br") && File.Exists(file + ".br"))
        {
            return new SoftwareWebAsset(File.OpenRead(file + ".br"), "br");
        }
        if (AcceptsEncoding(acceptEncoding, "gzip") && File.Exists(file + ".gz"))
        {
            return new SoftwareWebAsset(File.OpenRead(file + ".gz"), "gzip");
        }
        return null;
    }

    private static bool AcceptsEncoding(string header, string encoding)
        => header.Split(',').Select(static part => part.Split(';')).Any(part =>
            string.Equals(part[0].Trim(), encoding, StringComparison.OrdinalIgnoreCase)
            && !part.Skip(1).Any(static q => q.Trim().Replace(" ", "", StringComparison.Ordinal) is "q=0" or "q=0.0" or "q=0.00" or "q=0.000"));

    private static void TryDelete(string path, bool isDirectory)
    {
        try
        {
            if (isDirectory && Directory.Exists(path)) { Directory.Delete(path, recursive: true); }
            else if (!isDirectory && File.Exists(path)) { File.Delete(path); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to install web bundle for {SoftwareId} from {Url}.")]
    private static partial void LogInstallFailed(ILogger logger, Exception error, string softwareId, string url);
}
