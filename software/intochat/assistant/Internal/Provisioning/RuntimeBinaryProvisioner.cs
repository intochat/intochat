using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Software.Assistant.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Provisioning;

internal sealed record RuntimeBinaryArchive(
    string RuntimeName,
    string Version,
    string ExecutableRelativePath,
    LlamaCppAssetFile PrimaryArchive,
    LlamaCppAssetFile? CompanionArchive = null);

internal sealed record RuntimeBinaryInstallResult(
    string RuntimeName,
    string Version,
    string ExecutablePath,
    bool DownloadedFromNetwork);

internal sealed class RuntimeBinaryProvisioner(
    ArtifactDownloadHttpClient downloadClient,
    IConfiguration? configuration = null,
    IOptions<AssistantOptions>? options = null,
    ILogger<RuntimeBinaryProvisioner>? logger = null,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    public string ResolveRuntimeBinRoot()
    {
        var configured = configuration?["IntoChatOS:RuntimeBinDirectory"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_RUNTIME_BIN_DIR");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured.Trim());
        }

        var home = configuration?["IntoChatOS:Home"]
            ?? Environment.GetEnvironmentVariable("INTOCHAT_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        return Path.Combine(home.Trim(), "runtime-bin");
    }

    public Task<RuntimeBinaryInstallResult> EnsureLlamaServerAsync(Hardware hardware, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(hardware);
        var package = LlamaCppModels.SelectBinaryPackage(hardware);
        var archive = new RuntimeBinaryArchive(
            RuntimeName: "llama-server",
            Version: package.Version,
            ExecutableRelativePath: package.ExecutableRelativePath,
            PrimaryArchive: package.PrimaryArchive,
            CompanionArchive: package.CompanionArchive);
        return EnsureRuntimeArchiveAsync(archive, ct);
    }

    public Task<RuntimeBinaryInstallResult> EnsureDatabaseSidecarAsync(
        RuntimeBinaryArchive sidecarArchive,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(sidecarArchive);
        return EnsureRuntimeArchiveAsync(sidecarArchive, ct);
    }

    public async Task<RuntimeBinaryInstallResult> EnsureRuntimeArchiveAsync(
        RuntimeBinaryArchive archive,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(archive);

        var targetDir = Path.Combine(ResolveRuntimeBinRoot(), SanitizeSegment(archive.RuntimeName), SanitizeSegment(archive.Version));
        var existingExe = FindExecutable(targetDir, archive.ExecutableRelativePath);
        if (existingExe is not null)
        {
            return new RuntimeBinaryInstallResult(archive.RuntimeName, archive.Version, existingExe, DownloadedFromNetwork: false);
        }

        Directory.CreateDirectory(targetDir);
        var startedAt = _time.GetUtcNow();

        await DownloadVerifyAndExtractAsync(archive.PrimaryArchive, targetDir, ct);
        if (archive.CompanionArchive is not null)
        {
            await DownloadVerifyAndExtractAsync(archive.CompanionArchive, targetDir, ct);
        }

        var installedExe = FindExecutable(targetDir, archive.ExecutableRelativePath)
            ?? throw new FileNotFoundException(
                $"Runtime binary '{archive.ExecutableRelativePath}' was not found after extracting '{archive.PrimaryArchive.FileName}'.",
                Path.Combine(targetDir, archive.ExecutableRelativePath));

        var arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        IntoChatTelemetry.ProvisionerRuntimeBinaryInstalled.Add(
            1,
            new KeyValuePair<string, object?>("runtime", archive.RuntimeName),
            new KeyValuePair<string, object?>("arch", arch));

        logger?.LogInformation(
            "Provisioned verified runtime binary {Runtime} {Version} ({Arch}) at {Path} in {ElapsedMs}ms.",
            archive.RuntimeName,
            archive.Version,
            arch,
            installedExe,
            (_time.GetUtcNow() - startedAt).TotalMilliseconds);

        return new RuntimeBinaryInstallResult(archive.RuntimeName, archive.Version, installedExe, DownloadedFromNetwork: true);
    }

    public async Task<bool> VerifyAssetHeadAsync(Uri uri, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        using var request = new HttpRequestMessage(HttpMethod.Head, uri);
        using var response = await downloadClient.Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            IntoChatTelemetry.ProvisionerHeadVerifiedCount.Add(1);
            return true;
        }

        return false;
    }

    private async Task DownloadVerifyAndExtractAsync(LlamaCppAssetFile asset, string targetDir, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(asset.Sha256))
        {
            throw new InvalidOperationException($"Runtime archive '{asset.FileName}' is missing a pinned SHA-256 digest.");
        }

        var archivePath = Path.Combine(targetDir, asset.FileName);
        var partPath = archivePath + ".part";
        var downloadUri = ResolveArchiveUri(asset);

        if (!File.Exists(archivePath) || !await ResumableCasDownloader.VerifySha256Async(archivePath, asset.Sha256, ct))
        {
            using var response = await downloadClient.Http.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            await using (var remoteStream = await response.Content.ReadAsStreamAsync(ct))
            await using (var fileStream = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 262_144, useAsync: true))
            {
                await remoteStream.CopyToAsync(fileStream, ct);
                await fileStream.FlushAsync(ct);
            }

            var actualSha = await ResumableCasDownloader.ComputeSha256HexAsync(partPath, ct);
            if (!string.Equals(actualSha, asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteFile(partPath);
                throw new InvalidDataException($"sha256_mismatch: runtime archive '{asset.FileName}' expected {asset.Sha256}, got {actualSha}.");
            }

            IntoChatTelemetry.ProvisionerSha256Verified.Add(1);
            File.Move(partPath, archivePath, overwrite: true);
        }

        ExtractArchive(archivePath, targetDir);
    }

    private Uri ResolveArchiveUri(LlamaCppAssetFile asset)
    {
        if (asset.Url.IsLoopback)
        {
            return asset.Url;
        }

        if (options?.Value.ArtifactMirrorBaseUri is { } mirror)
        {
            var baseUri = mirror.AbsoluteUri.EndsWith('/') ? mirror : new Uri(mirror.AbsoluteUri + "/");
            return new Uri(baseUri, $"runtime-bin/{Uri.EscapeDataString(asset.FileName)}");
        }

        return asset.Url;
    }

    private static void ExtractArchive(string archivePath, string targetDir)
    {
        if (archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archivePath, targetDir, overwriteFiles: true);
            return;
        }

        if (archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)
            || archivePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase))
        {
            using var fileStream = File.OpenRead(archivePath);
            using var gzip = new GZipStream(fileStream, CompressionMode.Decompress);
            TarFile.ExtractToDirectory(gzip, targetDir, overwriteFiles: true);
        }
    }

    private static string? FindExecutable(string targetDir, string executableRelativePath)
    {
        if (!Directory.Exists(targetDir))
        {
            return null;
        }

        var direct = Path.Combine(targetDir, executableRelativePath);
        if (File.Exists(direct))
        {
            return direct;
        }

        var fileName = Path.GetFileName(executableRelativePath);
        return Directory.EnumerateFiles(targetDir, fileName, SearchOption.AllDirectories).FirstOrDefault();
    }

    private static string SanitizeSegment(string raw)
    {
        var chars = raw.Trim().ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                chars[i] = '_';
            }
        }

        return new string(chars);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
    }
}
