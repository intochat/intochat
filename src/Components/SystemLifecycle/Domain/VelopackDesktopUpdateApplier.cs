using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Http;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.SystemLifecycle.Domain;

public sealed record PreparedUpdateCommand(string ExecutablePath, IReadOnlyList<string> Arguments);

public sealed class VelopackDesktopUpdateApplier : ISystemUpdateApplier
{
    public const string Kind = "velopack-desktop";
    public const string DefaultPublicFeedUrl = "https://releases.intochat.io/stable/";
    public const string DefaultGitHubFallbackFeedUrl = "https://github.com/intochat/intochat/releases/latest/download/";

    private readonly Ed25519ReleaseVerifier _verifier;
    private readonly VelopackUpdateTransport _transport;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task> _launchUpdaterAsync;
    private readonly Action? _requestKernelShutdown;
    private readonly string _cacheRootDir;
    private readonly string _runtimeIdentifier;
    private readonly string _channel;
    private readonly string _expectedArchitecture;
    private readonly Uri _publicFeedBaseUri;
    private readonly string? _updateExecutableOverride;
    private readonly ILogger _logger;

    public VelopackDesktopUpdateApplier(
        IEgress egress,
        SovereignHome home,
        SystemLifecycleOptions? options = null,
        Ed25519ReleaseVerifier? verifier = null,
        string? runtimeIdentifierOverride = null,
        string? channelOverride = null,
        string? updateExecutableOverride = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task>? launchUpdaterOverride = null,
        ILogger<VelopackDesktopUpdateApplier>? logger = null,
        Action? requestKernelShutdown = null)
        : this(
            verifier ?? new Ed25519ReleaseVerifier(),
            VelopackUpdateTransport.ResolveHomeCacheRoot(home),
            VelopackUpdateTransport.ResolvePublicFeedBaseUri(options),
            VelopackUpdateTransport.CreateEgressFetcher(egress),
            runtimeIdentifierOverride,
            channelOverride,
            updateExecutableOverride,
            launchUpdaterOverride,
            logger,
            VelopackUpdateTransport.ResolveFallbackFeedBaseUri(options),
            requestKernelShutdown)
    {
    }

    public VelopackDesktopUpdateApplier(
        Ed25519ReleaseVerifier verifier,
        string cacheRootDir,
        Uri publicFeedBaseUri,
        Func<Uri, bool, CancellationToken, Task<byte[]?>> fetchBytesAsync,
        string? runtimeIdentifierOverride = null,
        string? channelOverride = null,
        string? updateExecutableOverride = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task>? launchUpdaterOverride = null,
        ILogger<VelopackDesktopUpdateApplier>? logger = null,
        Uri? fallbackFeedBaseUri = null,
        Action? requestKernelShutdown = null)
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRootDir);
        _cacheRootDir = Path.GetFullPath(cacheRootDir);
        _publicFeedBaseUri = publicFeedBaseUri ?? throw new ArgumentNullException(nameof(publicFeedBaseUri));
        ArgumentNullException.ThrowIfNull(fetchBytesAsync);
        _runtimeIdentifier = !string.IsNullOrWhiteSpace(runtimeIdentifierOverride) ? runtimeIdentifierOverride.Trim() : ClientPlatformTargets.DefaultHostToken();
        _channel = !string.IsNullOrWhiteSpace(channelOverride) ? channelOverride.Trim() : ClientPlatformTargets.Parse(_runtimeIdentifier).VelopackChannel();
        _expectedArchitecture = _runtimeIdentifier.Contains("arm64", StringComparison.OrdinalIgnoreCase) ? "arm64" : "x86_64";
        _updateExecutableOverride = updateExecutableOverride;
        _launchUpdaterAsync = launchUpdaterOverride ?? VelopackUpdateTransport.DefaultLaunchUpdaterAsync;
        _requestKernelShutdown = requestKernelShutdown;
        _logger = (ILogger?)logger ?? NullLogger<VelopackDesktopUpdateApplier>.Instance;
        _transport = new VelopackUpdateTransport(fetchBytesAsync, _runtimeIdentifier, _channel, _publicFeedBaseUri, fallbackFeedBaseUri, _logger);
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
        var (feedJson, manifest, sourceBaseUri) = await _transport.DiscoverSignedFeedAsync(peerCacheUris, ct).ConfigureAwait(false);
        if (manifest is null || sourceBaseUri is null)
        {
            return null;
        }

        _verifier.VerifyOrThrow(manifest, minimumSecurityEpoch, _expectedArchitecture);
        if (!string.IsNullOrWhiteSpace(currentVersion)
            && !BareMetalAbSlotUpdateApplier.IsStrictlyNewerOrDistinctVersion(currentVersion, manifest.Version))
        {
            return null;
        }

        await PersistFeedCacheAsync(feedJson, manifest, ct).ConfigureAwait(false);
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
        _ = Directory.CreateDirectory(RidCacheDirectory);

        var (pkgName, expectedSha256) = await ResolveTargetPackageAsync(manifest, ct).ConfigureAwait(false);
        var downloaded = await DownloadPackageAsync(manifest, pkgName, expectedSha256, peerCacheUris, ct).ConfigureAwait(false);
        var actualSha = Convert.ToHexStringLower(SHA256.HashData(downloaded));
        if (!string.Equals(actualSha, expectedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Velopack package SHA-256 verification failed for '{pkgName}' (expected {expectedSha256}, got {actualSha}).");
        }

        await VelopackUpdateTransport.AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, pkgName), downloaded, ct).ConfigureAwait(false);
        await PersistFeedCacheAsync(feedJson: null, manifest, ct).ConfigureAwait(false);
        return (OsSlot.Unknown, actualSha);
    }

    public PreparedUpdateCommand? PrepareApplyCommand(SignedOsReleaseManifest stagedManifest, int? waitPid = null)
    {
        ArgumentNullException.ThrowIfNull(stagedManifest);
        var updaterExe = ResolveUpdateExecutablePath();
        if (updaterExe is null)
        {
            return null;
        }

        var pid = waitPid ?? Environment.ProcessId;
        IReadOnlyList<string> args = ["apply", "--restart", "--silent", "--package", RidCacheDirectory, "--waitPid", pid.ToString(CultureInfo.InvariantCulture)];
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

    private async Task PersistFeedCacheAsync(byte[]? feedJson, SignedOsReleaseManifest manifest, CancellationToken ct)
    {
        _ = Directory.CreateDirectory(RidCacheDirectory);
        if (feedJson is { Length: > 0 })
        {
            await VelopackUpdateTransport.AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, $"releases.{_channel}.json"), feedJson, ct).ConfigureAwait(false);
        }

        var manifestBytes = JsonSerializer.SerializeToUtf8Bytes(manifest, SystemLifecycleJsonContext.Default.SignedOsReleaseManifest);
        await VelopackUpdateTransport.AtomicWriteFileAsync(Path.Combine(RidCacheDirectory, $"releases.{_channel}.manifest.json"), manifestBytes, ct).ConfigureAwait(false);
    }

    private async Task<(string PkgName, string ExpectedSha256)> ResolveTargetPackageAsync(SignedOsReleaseManifest manifest, CancellationToken ct)
    {
        var feedPath = Path.Combine(RidCacheDirectory, $"releases.{_channel}.json");
        var feedJson = File.Exists(feedPath) ? await File.ReadAllBytesAsync(feedPath, ct).ConfigureAwait(false) : null;
        var pkgName = VelopackReleaseFeedCatalog.ExtractFileNameFromDownloadUrl(manifest.DownloadUrl)
            ?? VelopackReleaseFeedCatalog.ResolveBestNupkgFileName(feedJson, currentVersion: null, manifest, _channel);
        var expectedSha256 = VelopackReleaseFeedCatalog.ResolveExpectedAssetSha256(feedJson, pkgName) ?? manifest.RootfsImageSha256;
        return (pkgName, expectedSha256);
    }

    private async Task<byte[]> DownloadPackageAsync(
        SignedOsReleaseManifest manifest,
        string pkgName,
        string expectedSha256,
        IReadOnlyList<Uri> peerCacheUris,
        CancellationToken ct)
    {
        var fromPeer = await _transport.TryDownloadPackageFromPeersAsync(peerCacheUris, pkgName, expectedSha256, ct).ConfigureAwait(false);
        if (fromPeer is not null)
        {
            return fromPeer;
        }

        var fallbackUri = !string.IsNullOrWhiteSpace(manifest.DownloadUrl) && Uri.TryCreate(manifest.DownloadUrl, UriKind.Absolute, out var u)
            ? u
            : VelopackReleaseFeedCatalog.BuildAssetUri(VelopackReleaseFeedCatalog.BuildPublicRidBaseUri(_publicFeedBaseUri, _runtimeIdentifier), pkgName);
        var downloaded = await _transport.SafeFetchAsync(fallbackUri, isPeer: false, ct).ConfigureAwait(false);
        return downloaded is { Length: > 0 }
            ? downloaded
            : throw new IOException($"Failed to download Velopack package '{pkgName}' from Mesh peers or public release feed.");
    }

    private string? ResolveUpdateExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(_updateExecutableOverride) && File.Exists(_updateExecutableOverride))
        {
            return _updateExecutableOverride;
        }

        var baseDir = AppContext.BaseDirectory;
        string[] candidates = OperatingSystem.IsWindows()
            ? [Path.GetFullPath(Path.Combine(baseDir, "..", "Update.exe")), Path.Combine(baseDir, "Update.exe")]
            : [Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "MacOS", "UpdateMac")), Path.Combine(baseDir, "UpdateNix")];
        return candidates.FirstOrDefault(File.Exists);
    }
}
