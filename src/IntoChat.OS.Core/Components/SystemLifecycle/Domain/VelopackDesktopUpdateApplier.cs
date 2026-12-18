using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

/// <summary>Prepared detached updater invocation including <c>--waitPid</c> so the Kernel can flush and exit cleanly.</summary>
public sealed record PreparedUpdateCommand(string ExecutablePath, IReadOnlyList<string> Arguments);

/// <summary>Hosted Desktop Harness adapter for <see cref="ISystemUpdateApplier"/> with Mesh <c>:7443</c> peer-first delta cache.</summary>
public sealed class VelopackDesktopUpdateApplier : ISystemUpdateApplier
{
    public const string Kind = "velopack-desktop";
    public const string DefaultPublicFeedUrl = "https://releases.intochat.io/stable/";
    public const string DefaultGitHubFallbackFeedUrl = "https://github.com/intochat/intochat/releases/latest/download/";
    private readonly Ed25519ReleaseVerifier _verifier;
    private readonly Func<Uri, bool, CancellationToken, Task<byte[]?>> _fetchBytesAsync;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task> _launchUpdaterAsync;
    private readonly Action? _requestKernelShutdown;
    private readonly string _cacheRootDir;
    private readonly string _runtimeIdentifier;
    private readonly string _channel;
    private readonly string _expectedArchitecture;
    private readonly Uri _publicFeedBaseUri;
    private readonly Uri? _fallbackFeedBaseUri;
    private readonly string? _updateExecutableOverride;
    private readonly ILogger _logger;

    public VelopackDesktopUpdateApplier(
        IEgress egress, SovereignHome home, SystemLifecycleOptions? options = null, Ed25519ReleaseVerifier? verifier = null,
        string? runtimeIdentifierOverride = null, string? channelOverride = null, string? updateExecutableOverride = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task>? launchUpdaterOverride = null, ILogger<VelopackDesktopUpdateApplier>? logger = null,
        Action? requestKernelShutdown = null)
        : this(verifier ?? new Ed25519ReleaseVerifier(), ResolveHomeCacheRoot(home), ResolvePublicFeedBaseUri(options), CreateEgressFetcher(egress),
            runtimeIdentifierOverride, channelOverride, updateExecutableOverride, launchUpdaterOverride, logger, ResolveFallbackFeedBaseUri(options), requestKernelShutdown)
    {
    }

    public VelopackDesktopUpdateApplier(
        Ed25519ReleaseVerifier verifier, string cacheRootDir, Uri publicFeedBaseUri, Func<Uri, bool, CancellationToken, Task<byte[]?>> fetchBytesAsync,
        string? runtimeIdentifierOverride = null, string? channelOverride = null, string? updateExecutableOverride = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task>? launchUpdaterOverride = null, ILogger<VelopackDesktopUpdateApplier>? logger = null,
        Uri? fallbackFeedBaseUri = null, Action? requestKernelShutdown = null)
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRootDir);
        _cacheRootDir = Path.GetFullPath(cacheRootDir);
        _publicFeedBaseUri = publicFeedBaseUri ?? throw new ArgumentNullException(nameof(publicFeedBaseUri));
        _fallbackFeedBaseUri = fallbackFeedBaseUri;
        _fetchBytesAsync = fetchBytesAsync ?? throw new ArgumentNullException(nameof(fetchBytesAsync));
        _runtimeIdentifier = !string.IsNullOrWhiteSpace(runtimeIdentifierOverride) ? runtimeIdentifierOverride.Trim() : ClientPlatformTargets.DefaultHostToken();
        _channel = !string.IsNullOrWhiteSpace(channelOverride) ? channelOverride.Trim() : ClientPlatformTargets.Parse(_runtimeIdentifier).VelopackChannel();
        _expectedArchitecture = _runtimeIdentifier.Contains("arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x86_64";
        _updateExecutableOverride = updateExecutableOverride;
        _launchUpdaterAsync = launchUpdaterOverride ?? DefaultLaunchUpdaterAsync;
        _requestKernelShutdown = requestKernelShutdown;
        _logger = (ILogger?)logger ?? NullLogger<VelopackDesktopUpdateApplier>.Instance;
    }

    public string ApplierKind => Kind;

    public string RidCacheDirectory => Path.Combine(_cacheRootDir, _runtimeIdentifier);

    public async Task<SignedOsReleaseManifest?> CheckLatestAsync(
        string currentVersion,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(peerCacheUris);
        var (feedJson, manifest, sourceBaseUri) = await DiscoverSignedFeedAsync(peerCacheUris, ct).ConfigureAwait(false);
        if (manifest is null || sourceBaseUri is null) { return null; }

        _verifier.VerifyOrThrow(manifest, minimumSecurityEpoch, _expectedArchitecture);
        if (!string.IsNullOrWhiteSpace(currentVersion)
            && !BareMetalAbSlotUpdateApplier.IsStrictlyNewerOrDistinctVersion(currentVersion, manifest.Version))
        {
            return null;
        }

        Directory.CreateDirectory(RidCacheDirectory);
        if (feedJson is { Length: > 0 })
        {
            await AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, $"releases.{_channel}.json"), feedJson, ct).ConfigureAwait(false);
        }

        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest);
        await AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, $"releases.{_channel}.manifest.json"), manifestBytes, ct).ConfigureAwait(false);

        var pkgName = VelopackReleaseFeedCatalog.ResolveBestNupkgFileName(feedJson, currentVersion, manifest, _channel);
        return manifest with { DownloadUrl = VelopackReleaseFeedCatalog.BuildAssetUri(sourceBaseUri, pkgName).AbsoluteUri };
    }

    public async Task<(OsSlot TargetSlot, string VerityOrPackageHash)> StageAsync(
        SignedOsReleaseManifest manifest,
        long minimumSecurityEpoch,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(peerCacheUris);

        _verifier.VerifyOrThrow(manifest, minimumSecurityEpoch, _expectedArchitecture);
        Directory.CreateDirectory(RidCacheDirectory);

        var feedPath = Path.Combine(RidCacheDirectory, $"releases.{_channel}.json");
        var feedJson = File.Exists(feedPath) ? await File.ReadAllBytesAsync(feedPath, ct).ConfigureAwait(false) : null;
        var pkgName = VelopackReleaseFeedCatalog.ExtractFileNameFromDownloadUrl(manifest.DownloadUrl)
            ?? VelopackReleaseFeedCatalog.ResolveBestNupkgFileName(feedJson, currentVersion: null, manifest, _channel);
        var expectedSha256 = VelopackReleaseFeedCatalog.ResolveExpectedAssetSha256(feedJson, pkgName) ?? manifest.RootfsImageSha256;

        byte[]? downloaded = null;
        foreach (var peerBase in VelopackReleaseFeedCatalog.NormalizePeerBaseUris(peerCacheUris, _runtimeIdentifier))
        {
            var candidate = await SafeFetchAsync(VelopackReleaseFeedCatalog.BuildAssetUri(peerBase, pkgName), isPeer: true, ct).ConfigureAwait(false);
            if (candidate is { Length: > 0 } && MatchesSha256(candidate, expectedSha256))
            {
                downloaded = candidate;
                break;
            }
        }

        if (downloaded is null)
        {
            var fallbackUri = !string.IsNullOrWhiteSpace(manifest.DownloadUrl) && Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var u)
                ? u
                : VelopackReleaseFeedCatalog.BuildAssetUri(VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(_publicFeedBaseUri, _runtimeIdentifier), pkgName);
            downloaded = await SafeFetchAsync(fallbackUri, isPeer: false, ct).ConfigureAwait(false);
        }

        if (downloaded is not { Length: > 0 })
        {
            throw new IOException($"Failed to download Velopack package '{pkgName}' from Mesh peers or public release feed.");
        }

        var actualSha = Convert.ToHexStringLower(SHA256.HashData(downloaded));
        if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Velopack package SHA-256 verification failed for '{pkgName}' (expected {expectedSha256}, got {actualSha}).");
        }

        await AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, pkgName), downloaded, ct).ConfigureAwait(false);
        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest);
        await AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, $"releases.{_channel}.manifest.json"), manifestBytes, ct).ConfigureAwait(false);
        return (OsSlot.Unknown, actualSha);
    }

    /// <summary>
    /// Builds the detached Velopack apply command with <c>--waitPid &lt;pid&gt;</c> so <c>Update.exe</c> /
    /// <c>UpdateMac</c> / <c>UpdateNix</c> waits for the Kernel process to flush and exit before replacing files.
    /// </summary>
    public PreparedUpdateCommand? PrepareApplyCommand(SignedOsReleaseManifest stagedManifest, int? waitPid = null)
    {
        ArgumentNullException.ThrowIfNull(stagedManifest);
        var updaterExe = ResolveUpdateExecutablePath();
        if (updaterExe is null)
        {
            return null;
        }

        var pid = waitPid ?? Environment.ProcessId;
        IReadOnlyList<string> args =
        [
            "apply",
            "--restart",
            "--silent",
            "--package",
            RidCacheDirectory,
            "--waitPid",
            pid.ToString(CultureInfo.InvariantCulture),
        ];
        return new PreparedUpdateCommand(updaterExe, args);
    }

    public async Task ApplyAndRestartAsync(SignedOsReleaseManifest stagedManifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stagedManifest);
        var command = PrepareApplyCommand(stagedManifest);
        if (command is null)
        {
            _logger.LogInformation("Velopack updater executable not present in dev layout; staged v{Version} cached at {CacheDir}.", stagedManifest.Version, RidCacheDirectory);
            return;
        }

        await _launchUpdaterAsync(command.ExecutablePath, command.Arguments, ct).ConfigureAwait(false);
        _requestKernelShutdown?.Invoke();
    }

    private async Task<(byte[]? FeedJson, SignedOsReleaseManifest? Manifest, Uri? BaseUri)> DiscoverSignedFeedAsync(IReadOnlyList<Uri> peerCacheUris, CancellationToken ct)
    {
        foreach (var peerBase in VelopackReleaseFeedCatalog.NormalizePeerBaseUris(peerCacheUris, _runtimeIdentifier))
        {
            var manifest = await TryFetchManifestAsync(VelopackReleaseFeedCatalog.BuildAssetUri(peerBase, $"releases.{_channel}.manifest.json"), isPeer: true, ct).ConfigureAwait(false);
            if (manifest is not null)
            {
                var feed = await SafeFetchAsync(VelopackReleaseFeedCatalog.BuildAssetUri(peerBase, $"releases.{_channel}.json"), isPeer: true, ct).ConfigureAwait(false);
                return (feed, manifest, peerBase);
            }
        }

        var publicBase = VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(_publicFeedBaseUri, _runtimeIdentifier);
        var publicManifest = await TryFetchManifestAsync(VelopackReleaseFeedCatalog.BuildAssetUri(publicBase, $"releases.{_channel}.manifest.json"), isPeer: false, ct).ConfigureAwait(false);
        if (publicManifest is not null)
        {
            var publicFeed = await SafeFetchAsync(VelopackReleaseFeedCatalog.BuildAssetUri(publicBase, $"releases.{_channel}.json"), isPeer: false, ct).ConfigureAwait(false);
            return (publicFeed, publicManifest, publicBase);
        }

        if (_fallbackFeedBaseUri is not null && !Uri.Equals(_fallbackFeedBaseUri, _publicFeedBaseUri))
        {
            var fallbackBase = VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(_fallbackFeedBaseUri, _runtimeIdentifier);
            var fallbackManifest = await TryFetchManifestAsync(VelopackReleaseFeedCatalog.BuildAssetUri(fallbackBase, $"releases.{_channel}.manifest.json"), isPeer: false, ct).ConfigureAwait(false);
            if (fallbackManifest is not null)
            {
                var fallbackFeed = await SafeFetchAsync(VelopackReleaseFeedCatalog.BuildAssetUri(fallbackBase, $"releases.{_channel}.json"), isPeer: false, ct).ConfigureAwait(false);
                return (fallbackFeed, fallbackManifest, fallbackBase);
            }
        }

        return (null, null, null);
    }

    private async Task<SignedOsReleaseManifest?> TryFetchManifestAsync(Uri uri, bool isPeer, CancellationToken ct)
    {
        var bytes = await SafeFetchAsync(uri, isPeer, ct).ConfigureAwait(false);
        if (bytes is not { Length: > 0 }) { return null; }
        try { return JsonSerializer.Deserialize(bytes, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest); }
        catch (JsonException) { return null; }
    }

    private async Task<byte[]?> SafeFetchAsync(Uri uri, bool isPeer, CancellationToken ct)
    {
        try { return await _fetchBytesAsync(uri, isPeer, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            _logger.LogDebug(ex, "Update feed source {Uri} unavailable.", uri);
            return null;
        }
    }

    private string? ResolveUpdateExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(_updateExecutableOverride) && File.Exists(_updateExecutableOverride)) { return _updateExecutableOverride; }
        var baseDir = AppContext.BaseDirectory;
        string[] candidates = OperatingSystem.IsWindows()
            ? [Path.GetFullPath(Path.Combine(baseDir, "..", "Update.exe")), Path.Combine(baseDir, "Update.exe")]
            : [Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "MacOS", "UpdateMac")), Path.Combine(baseDir, "UpdateNix")];
        return candidates.FirstOrDefault(File.Exists);
    }

    private static bool MatchesSha256(byte[] payload, string expectedHex)
        => string.Equals(Convert.ToHexStringLower(SHA256.HashData(payload)), expectedHex, StringComparison.OrdinalIgnoreCase);

    private static async Task AtomicWriteFileAsync(string targetPath, byte[] content, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var tmp = $"{targetPath}.{Guid.NewGuid():N}.tmp";
        await File.WriteAllBytesAsync(tmp, content, ct).ConfigureAwait(false);
        File.Move(tmp, targetPath, overwrite: true);
    }

    private static string ResolveHomeCacheRoot(SovereignHome home) => Path.Combine((home ?? throw new ArgumentNullException(nameof(home))).RootPath, "cache", "updates", "velopack");

    private static Uri ResolvePublicFeedBaseUri(SystemLifecycleOptions? options)
        => Uri.TryCreate(options?.ReleaseManifestUrl, UriKind.Absolute, out var u) ? u : new Uri(DefaultPublicFeedUrl, UriKind.Absolute);

    private static Uri? ResolveFallbackFeedBaseUri(SystemLifecycleOptions? options)
        => Uri.TryCreate(options?.GitHubFallbackFeedUrl, UriKind.Absolute, out var u) ? u : new Uri(DefaultGitHubFallbackFeedUrl, UriKind.Absolute);

    private static Func<Uri, bool, CancellationToken, Task<byte[]?>> CreateEgressFetcher(IEgress egress)
    {
        ArgumentNullException.ThrowIfNull(egress);
        return async (uri, isPeer, ct) =>
        {
            using var client = egress.Client(isPeer ? "digitalbrain.mesh.peer" : SystemUpdateDownloader.PublicUpdateEgressClient);
            using var resp = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.StatusCode == HttpStatusCode.NotFound) { return null; }
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        };
    }

    private static Task DefaultLaunchUpdaterAsync(string exe, IReadOnlyList<string> args, CancellationToken ct)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(exe, args) { CreateNoWindow = true }, ct);
}
