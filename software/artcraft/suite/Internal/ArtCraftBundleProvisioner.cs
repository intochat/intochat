using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Sandbox.Apps;

namespace ArtCraft.Software.Suite.Internal;

/// <summary>
/// Automatically resolves, downloads, and safely extracts the latest GitHub ArtCraft WASM web
/// bundles from <c>https://github.com/storytold/&lt;studio&gt;/releases</c> into
/// <c>~/.intochat/software/artcraft/&lt;studio&gt;/&lt;version&gt;/web/</c>.
/// </summary>
internal sealed class ArtCraftBundleProvisioner : ISoftwarePackageProvisioner
{
    public const string HttpClientName = "ArtCraftGitHub";

    private static readonly IReadOnlyDictionary<string, string> PinnedFallbackVersions =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["photocraft"] = "0.25.0",
            ["filmcraft"] = "0.18.0",
            ["vectorcraft"] = "0.22.0",
            ["lightcraft"] = "0.19.0",
            ["effectcraft"] = "0.22.0",
            ["designcraft"] = "0.18.0",
            ["pdfcraft"] = "0.19.0",
            ["wordcraft"] = "0.16.0",
            ["soundcraft"] = "0.18.0",
            ["deckcraft"] = "0.16.0",
            ["cadcraft"] = "0.18.0",
            ["gridcraft"] = "0.20.0",
            ["figcraft"] = "0.16.0",
            ["texturecraft"] = "0.4.0",
            ["materialcraft"] = "0.2.0",
        };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly string? _installRootOverride;
    private readonly ConcurrentDictionary<string, ArtCraftProvisionStatusResponse> _statuses =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Task<SoftwareProvisionStatus>> _inFlight =
        new(StringComparer.OrdinalIgnoreCase);

    public ArtCraftBundleProvisioner(IHttpClientFactory httpClientFactory)
        : this(httpClientFactory, null)
    {
    }

    internal ArtCraftBundleProvisioner(IHttpClientFactory httpClientFactory, string? installRootOverride)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        _httpClientFactory = httpClientFactory;
        _installRootOverride = installRootOverride;
    }

    public bool CanHandle(string packageId)
    {
        var desc = ArtCraftCatalog.Find(NormalizeId(packageId));
        return desc is not null && !string.Equals(desc.Id, "artcraft", StringComparison.OrdinalIgnoreCase);
    }

    public SoftwareProvisionStatus GetStatus(string packageId)
    {
        var s = GetStudioStatus(packageId);
        return ToSdkStatus(s);
    }

    public ArtCraftProvisionStatusResponse GetStudioStatus(string studioId)
    {
        var id = NormalizeId(studioId);
        var installedDir = ResolveStudioWebDirForRoot(id, _installRootOverride);
        var installedVersion = ResolveVersionFromWebDir(id, installedDir);

        if (_statuses.TryGetValue(id, out var live))
        {
            if (live.IsDownloading)
            {
                return live;
            }

            if (installedVersion is not null)
            {
                return new ArtCraftProvisionStatusResponse(
                    id,
                    Installed: true,
                    Version: installedVersion,
                    IsDownloading: false,
                    Progress: 1.0,
                    State: "installed",
                    Message: $"{FormatStudioTitle(id)} v{installedVersion} ready.");
            }

            return live;
        }

        if (installedVersion is not null)
        {
            return new ArtCraftProvisionStatusResponse(
                id,
                Installed: true,
                Version: installedVersion,
                IsDownloading: false,
                Progress: 1.0,
                State: "installed",
                Message: $"{FormatStudioTitle(id)} v{installedVersion} ready.");
        }

        return new ArtCraftProvisionStatusResponse(
            id,
            Installed: false,
            Version: null,
            IsDownloading: false,
            Progress: 0.0,
            State: "not-installed",
            Message: $"Ready to download latest {FormatStudioTitle(id)} from GitHub.");
    }

    public void StartBackgroundInstall(string studioId)
    {
        var id = NormalizeId(studioId);
        if (!CanHandle(id))
        {
            return;
        }

        _ = EnsureInstalledAsync(id, CancellationToken.None);
    }

    public Task<SoftwareProvisionStatus> EnsureInstalledAsync(string packageId, CancellationToken ct = default)
    {
        var id = NormalizeId(packageId);
        if (!CanHandle(id))
        {
            return Task.FromResult(new SoftwareProvisionStatus(
                id,
                IsInstalled: false,
                InstalledVersion: null,
                IsDownloading: false,
                Progress: 0.0,
                State: "unsupported",
                Error: $"Unknown ArtCraft studio '{packageId}'."));
        }

        return _inFlight.GetOrAdd(id, static (key, self) => self.RunProvisionAsync(key, CancellationToken.None), this);
    }

    private async Task<SoftwareProvisionStatus> RunProvisionAsync(string studioId, CancellationToken ct)
    {
        var title = FormatStudioTitle(studioId);
        var currentDir = ResolveStudioWebDirForRoot(studioId, _installRootOverride);
        var currentVersion = ResolveVersionFromWebDir(studioId, currentDir);

        SetStatus(studioId, new ArtCraftProvisionStatusResponse(
            studioId,
            Installed: currentVersion is not null,
            Version: currentVersion,
            IsDownloading: true,
            Progress: 0.05,
            State: "checking",
            Message: $"Checking latest {title} release on GitHub..."));

        try
        {
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            var release = await ResolveLatestWebBundleAsync(client, studioId, ct).ConfigureAwait(false);
            if (release is null)
            {
                if (currentVersion is not null)
                {
                    var cached = new ArtCraftProvisionStatusResponse(
                        studioId,
                        Installed: true,
                        Version: currentVersion,
                        IsDownloading: false,
                        Progress: 1.0,
                        State: "installed",
                        Message: $"Using cached {title} v{currentVersion}.");
                    SetStatus(studioId, cached);
                    return ToSdkStatus(cached);
                }

                var unavailable = new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: false,
                    Version: null,
                    IsDownloading: false,
                    Progress: 0.0,
                    State: "error",
                    Message: $"Could not find a GitHub web release for {title}.",
                    Error: $"No GitHub web release asset found for storytold/{studioId}.");
                SetStatus(studioId, unavailable);
                return ToSdkStatus(unavailable);
            }

            var (version, downloadUrl) = release.Value;
            if (string.Equals(currentVersion, version, StringComparison.OrdinalIgnoreCase) && currentDir is not null)
            {
                var upToDate = new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: true,
                    Version: currentVersion,
                    IsDownloading: false,
                    Progress: 1.0,
                    State: "installed",
                    Message: $"{title} v{currentVersion} is already up to date.");
                SetStatus(studioId, upToDate);
                return ToSdkStatus(upToDate);
            }

            var studioBaseDir = GetStudioInstallBaseDir(studioId, _installRootOverride);
            Directory.CreateDirectory(studioBaseDir);

            var tmpZipPath = Path.Combine(studioBaseDir, $".tmp-{Guid.NewGuid():N}.zip");
            var stagingWebDir = Path.Combine(studioBaseDir, $".stage-{Guid.NewGuid():N}");
            var targetWebDir = Path.Combine(studioBaseDir, version, "web");

            try
            {
                SetStatus(studioId, new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: currentVersion is not null,
                    Version: currentVersion,
                    IsDownloading: true,
                    Progress: 0.12,
                    State: "downloading",
                    Message: $"Downloading {title} v{version} from GitHub..."));

                using var resp = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                _ = resp.EnsureSuccessStatusCode();

                var totalBytes = resp.Content.Headers.ContentLength;
                await using (var remoteStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                await using (var fileStream = new FileStream(tmpZipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    var buffer = new byte[81920];
                    long copied = 0;
                    int read;
                    while ((read = await remoteStream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await fileStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        copied += read;
                        if (totalBytes is > 0)
                        {
                            var frac = 0.12 + 0.72 * Math.Clamp((double)copied / totalBytes.Value, 0.0, 1.0);
                            SetStatus(studioId, new ArtCraftProvisionStatusResponse(
                                studioId,
                                Installed: currentVersion is not null,
                                Version: currentVersion,
                                IsDownloading: true,
                                Progress: frac,
                                State: "downloading",
                                Message: $"Downloading {title} v{version} ({copied / (1024 * 1024.0):F1} MB)..."));
                        }
                    }
                }

                SetStatus(studioId, new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: currentVersion is not null,
                    Version: currentVersion,
                    IsDownloading: true,
                    Progress: 0.88,
                    State: "extracting",
                    Message: $"Extracting {title} v{version}..."));

                await using (var zipRead = new FileStream(tmpZipPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
                {
                    await ExtractArchiveSafelyAsync(zipRead, stagingWebDir, ct).ConfigureAwait(false);
                }

                if (Directory.Exists(targetWebDir))
                {
                    Directory.Delete(targetWebDir, recursive: true);
                }

                var versionDir = Path.GetDirectoryName(targetWebDir)!;
                Directory.CreateDirectory(versionDir);
                Directory.Move(stagingWebDir, targetWebDir);

                var done = new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: true,
                    Version: version,
                    IsDownloading: false,
                    Progress: 1.0,
                    State: "installed",
                    Message: $"{title} v{version} installed from GitHub.");
                SetStatus(studioId, done);
                return ToSdkStatus(done);
            }
            finally
            {
                TryDeleteFile(tmpZipPath);
                TryDeleteDirectory(stagingWebDir);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (currentVersion is not null)
            {
                var cached = new ArtCraftProvisionStatusResponse(
                    studioId,
                    Installed: true,
                    Version: currentVersion,
                    IsDownloading: false,
                    Progress: 1.0,
                    State: "installed",
                    Message: $"Using cached {title} v{currentVersion} (GitHub refresh failed: {ex.Message}).");
                SetStatus(studioId, cached);
                return ToSdkStatus(cached);
            }

            var failed = new ArtCraftProvisionStatusResponse(
                studioId,
                Installed: false,
                Version: null,
                IsDownloading: false,
                Progress: 0.0,
                State: "error",
                Message: $"Failed to install {title}.",
                Error: ex.Message);
            SetStatus(studioId, failed);
            return ToSdkStatus(failed);
        }
        finally
        {
            _inFlight.TryRemove(studioId, out _);
        }
    }

    internal static async Task ExtractArchiveSafelyAsync(
        Stream archiveStream,
        string destinationWebDir,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(archiveStream);
        if (string.IsNullOrWhiteSpace(destinationWebDir))
        {
            throw new ArgumentException("Destination web directory is required.", nameof(destinationWebDir));
        }

        if (Directory.Exists(destinationWebDir))
        {
            Directory.Delete(destinationWebDir, recursive: true);
        }

        Directory.CreateDirectory(destinationWebDir);
        var fullDestRoot = Path.GetFullPath(destinationWebDir);
        var rootWithSep = fullDestRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullDestRoot
            : fullDestRoot + Path.DirectorySeparatorChar;

        using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries)
        {
            var entryRel = entry.FullName.Replace('\\', '/').TrimStart('/');
            if (string.IsNullOrWhiteSpace(entryRel) || entryRel.EndsWith('/'))
            {
                continue;
            }

            var destPath = Path.GetFullPath(Path.Combine(fullDestRoot, entryRel.Replace('/', Path.DirectorySeparatorChar)));
            if (!destPath.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Archive entry '{entry.FullName}' escapes extraction root.");
            }

            var parentDir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            await using var inStream = await entry.OpenAsync(ct).ConfigureAwait(false);
            await using var outStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            await inStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
        }

        // Flatten single top-level directory if index.html resides one level deeper (matches CI artcraft-images.yaml).
        var rootIndex = Path.Combine(fullDestRoot, "index.html");
        if (!File.Exists(rootIndex))
        {
            var subDirs = Directory.GetDirectories(fullDestRoot);
            if (subDirs.Length == 1 && File.Exists(Path.Combine(subDirs[0], "index.html")))
            {
                var nestedRoot = subDirs[0];
                foreach (var dir in Directory.GetDirectories(nestedRoot))
                {
                    Directory.Move(dir, Path.Combine(fullDestRoot, Path.GetFileName(dir)));
                }

                foreach (var file in Directory.GetFiles(nestedRoot))
                {
                    File.Move(file, Path.Combine(fullDestRoot, Path.GetFileName(file)), overwrite: true);
                }

                Directory.Delete(nestedRoot, recursive: false);
            }
        }

        if (!File.Exists(rootIndex))
        {
            throw new InvalidDataException("Downloaded ArtCraft web bundle does not contain index.html.");
        }
    }

    private static async Task<(string Version, string DownloadUrl)?> ResolveLatestWebBundleAsync(
        HttpClient client,
        string studioId,
        CancellationToken ct)
    {
        var apiUrl = $"https://api.github.com/repos/storytold/{Uri.EscapeDataString(studioId)}/releases/latest";
        using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        AddOptionalGitHubAuth(req);

        try
        {
            using var resp = await client.SendAsync(req, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                await using var jsonStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                var dto = await JsonSerializer.DeserializeAsync(
                    jsonStream,
                    ArtCraftBridgeJsonContext.Default.GitHubReleaseDto,
                    ct).ConfigureAwait(false);

                var tag = (dto?.TagName ?? string.Empty).Trim().TrimStart('v', 'V');
                var asset = SelectWebAsset(studioId, dto?.Assets);
                if (!string.IsNullOrWhiteSpace(tag)
                    && asset is { BrowserDownloadUrl: { Length: > 0 } url }
                    && Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                    && string.Equals(parsed.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    return (tag, url);
                }
            }
            else if (resp.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.NotFound))
            {
                _ = resp.StatusCode;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _ = ex;
        }

        if (PinnedFallbackVersions.TryGetValue(studioId, out var fallbackVer))
        {
            var fallbackUrl = $"https://github.com/storytold/{studioId}/releases/download/v{fallbackVer}/{studioId}-web-{fallbackVer}.zip";
            return (fallbackVer, fallbackUrl);
        }

        return null;
    }

    private static GitHubReleaseAssetDto? SelectWebAsset(string studioId, GitHubReleaseAssetDto[]? assets)
    {
        if (assets is null || assets.Length == 0)
        {
            return null;
        }

        return assets.FirstOrDefault(a =>
                   !string.IsNullOrWhiteSpace(a.Name)
                   && a.Name.StartsWith($"{studioId}-web-", StringComparison.OrdinalIgnoreCase)
                   && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a =>
                   !string.IsNullOrWhiteSpace(a.Name)
                   && a.Name.Contains("-web-", StringComparison.OrdinalIgnoreCase)
                   && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
               ?? assets.FirstOrDefault(a =>
                   !string.IsNullOrWhiteSpace(a.Name)
                   && a.Name.Contains("web", StringComparison.OrdinalIgnoreCase)
                   && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    private static void AddOptionalGitHubAuth(HttpRequestMessage req)
    {
        var token = Environment.GetEnvironmentVariable("GITHUB_TOKEN")
                    ?? Environment.GetEnvironmentVariable("GH_TOKEN");
        if (!string.IsNullOrWhiteSpace(token))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Trim());
        }
    }

    private void SetStatus(string studioId, ArtCraftProvisionStatusResponse status)
        => _statuses[studioId] = status;

    private static string GetStudioInstallBaseDir(string studioId, string? installRootOverride)
    {
        if (!string.IsNullOrWhiteSpace(installRootOverride))
        {
            return Path.Combine(installRootOverride, studioId);
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, ".intochat", "software", "artcraft", studioId);
    }

    private static string? ResolveStudioWebDirForRoot(string studioId, string? installRootOverride)
    {
        if (!string.IsNullOrWhiteSpace(installRootOverride))
        {
            var overrideBase = Path.Combine(installRootOverride, studioId);
            if (!Directory.Exists(overrideBase))
            {
                return null;
            }

            var best = Directory.EnumerateDirectories(overrideBase)
                .Where(static ver => File.Exists(Path.Combine(ver, "web", "index.html")))
                .OrderByDescending(static ver => Path.GetFileName(ver), Comparer<string?>.Create(ArtCraftCatalog.CompareVersionedDirectoryNames))
                .Select(static ver => Path.Combine(ver, "web"))
                .FirstOrDefault();
            return best is null ? null : Path.GetFullPath(best);
        }

        return ArtCraftCatalog.ResolveStudioWebDir(studioId);
    }

    private static string? ResolveVersionFromWebDir(string studioId, string? webDir)
    {
        if (string.IsNullOrWhiteSpace(webDir))
        {
            return null;
        }

        var dirName = Path.GetFileName(webDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.Equals(dirName, "web", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(webDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var ver = Path.GetFileName(parent);
            return string.IsNullOrWhiteSpace(ver) ? null : ver.TrimStart('v', 'V');
        }

        var prefix = studioId + "-";
        if (dirName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && dirName.Length > prefix.Length)
        {
            return dirName[prefix.Length..].TrimStart('v', 'V');
        }

        return string.IsNullOrWhiteSpace(dirName) ? null : dirName;
    }

    private static string NormalizeId(string raw)
        => ArtCraftCatalog.Find(raw)?.Id ?? (raw ?? string.Empty).Trim().ToLowerInvariant();

    private static string FormatStudioTitle(string studioId)
        => ArtCraftCatalog.Find(studioId)?.Title ?? studioId;

    private static SoftwareProvisionStatus ToSdkStatus(ArtCraftProvisionStatusResponse s)
        => new(
            PackageId: s.StudioId,
            IsInstalled: s.Installed,
            InstalledVersion: s.Version,
            IsDownloading: s.IsDownloading,
            Progress: s.Progress,
            State: s.State,
            Message: s.Message,
            Error: s.Error);

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
