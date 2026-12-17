using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace IntoChat.OS.Release.Distribution;

public enum CompanionArchiveKind
{
    RawFile,
    Zip,
    TarGz,
}

public sealed record CompanionAssetDescriptor(
    string ToolId,
    string Version,
    string Rid,
    string AssetFileName,
    string DownloadUrl,
    string ExpectedSha256,
    CompanionArchiveKind ArchiveKind,
    string[] ExtractedBinaryNames,
    string? TargetRelativePath = null);

public sealed record CompanionStageReceipt(
    string Rid,
    string StageDirectory,
    string[] StagedFiles,
    string[] InstalledUserBinFiles);

/// <summary>
/// AOT-safe, cryptographically SHA-256 verified bootstrapper for IntoChat OS's pinned <c>hanzhad</c> companion stack:
/// <list type="bullet">
///   <item><c>hanzhad/pin-vault</c> <c>v2.1.0</c> (<c>pin-vault</c>, <c>pin-vault-gui</c>)</item>
///   <item><c>hanzhad/self-hosted-ci-runners</c> <c>v1.1.0</c> (<c>ci-runners</c>)</item>
///   <item><c>hanzhad/agent-devcontainers-orchestrator</c> <c>v1.2.0</c> (<c>devcontainer-orchestrator.sh</c>, <c>docker-compose.yml</c>)</item>
/// </list>
/// Every downloaded payload is verified against its pinned SHA-256 digest before extraction or staging; any mismatch
/// deletes the temporary payload and fails closed.
/// </summary>
public static class CompanionToolchainBootstrap
{
    public const int UsageExitCode = 2;

    public const string PinVaultVersion = "v2.1.0";
    public const string CiRunnersVersion = "v1.1.0";
    public const string DevContainersVersion = "v1.2.0";

    public const string PinVaultReleaseBaseUrl = "https://github.com/hanzhad/pin-vault/releases/download/v2.1.0/";
    public const string CiRunnersReleaseBaseUrl = "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/";
    public const string DevContainersReleaseBaseUrl = "https://github.com/hanzhad/agent-devcontainers-orchestrator/releases/download/v1.2.0/";

    public const string DisableAutoBootstrapEnvVar = "INTOCHAT_SKIP_COMPANION_BOOTSTRAP";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly CompanionAssetDescriptor CiRunnersLinuxX64Asset = new(
        ToolId: "self-hosted-ci-runners",
        Version: CiRunnersVersion,
        Rid: "linux-x64",
        AssetFileName: "ci-runners-linux-amd64",
        DownloadUrl: $"{CiRunnersReleaseBaseUrl}ci-runners-linux-amd64",
        ExpectedSha256: "191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368",
        ArchiveKind: CompanionArchiveKind.RawFile,
        ExtractedBinaryNames: ["ci-runners"],
        TargetRelativePath: "ci-runners");

    private static readonly IReadOnlyDictionary<string, CompanionAssetDescriptor[]> AssetsByRid =
        new Dictionary<string, CompanionAssetDescriptor[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["win-x64"] =
            [
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "win-x64",
                    AssetFileName: "pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip",
                    ExpectedSha256: "3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7",
                    ArchiveKind: CompanionArchiveKind.Zip,
                    ExtractedBinaryNames: ["pin-vault.exe", "pin-vault-gui.exe"]),
                .. BuildDevContainersAssets("win-x64"),
            ],
            ["win-arm64"] =
            [
                // shortcut: pin-vault v2.1.0 only publishes x86_64-pc-windows-msvc; switch to aarch64-pc-windows-msvc once released upstream.
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "win-arm64",
                    AssetFileName: "pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-x86_64-pc-windows-msvc.zip",
                    ExpectedSha256: "3acc657d332c8992a1d4140515344c03fa592d930eecce5d8c10b36ed8cbc1b7",
                    ArchiveKind: CompanionArchiveKind.Zip,
                    ExtractedBinaryNames: ["pin-vault.exe", "pin-vault-gui.exe"]),
                new(
                    ToolId: "self-hosted-ci-runners",
                    Version: CiRunnersVersion,
                    Rid: "win-arm64",
                    AssetFileName: "ci-runners-windows-arm64.exe",
                    DownloadUrl: $"{CiRunnersReleaseBaseUrl}ci-runners-windows-arm64.exe",
                    ExpectedSha256: "bc9459328b887b7673e379a4a49b2e9812d5198b3fa3f3eadc23644402e20e86",
                    ArchiveKind: CompanionArchiveKind.RawFile,
                    ExtractedBinaryNames: ["ci-runners.exe"],
                    TargetRelativePath: "ci-runners.exe"),
                .. BuildDevContainersAssets("win-arm64"),
            ],
            ["osx-arm64"] =
            [
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "osx-arm64",
                    AssetFileName: "pin-vault-v2.1.0-aarch64-apple-darwin.tar.gz",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-aarch64-apple-darwin.tar.gz",
                    ExpectedSha256: "56e9d69f615675006577546ef76c3862e18bcf444f4373fa87201d37a53f5f2f",
                    ArchiveKind: CompanionArchiveKind.TarGz,
                    ExtractedBinaryNames: ["pin-vault", "pin-vault-gui"]),
                new(
                    ToolId: "self-hosted-ci-runners",
                    Version: CiRunnersVersion,
                    Rid: "osx-arm64",
                    AssetFileName: "ci-runners-darwin-arm64",
                    DownloadUrl: $"{CiRunnersReleaseBaseUrl}ci-runners-darwin-arm64",
                    ExpectedSha256: "07bfd8f8d618797fe88050898e3db4c58265f52df7975c1a12c561e1508be5ad",
                    ArchiveKind: CompanionArchiveKind.RawFile,
                    ExtractedBinaryNames: ["ci-runners"],
                    TargetRelativePath: "ci-runners"),
                .. BuildDevContainersAssets("osx-arm64"),
            ],
            ["osx-x64"] =
            [
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "osx-x64",
                    AssetFileName: "pin-vault-v2.1.0-x86_64-apple-darwin.tar.gz",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-x86_64-apple-darwin.tar.gz",
                    ExpectedSha256: "91e2c5c867338f1b144da598f429a9c24a80fd8d332d862f5973877eeab01b32",
                    ArchiveKind: CompanionArchiveKind.TarGz,
                    ExtractedBinaryNames: ["pin-vault", "pin-vault-gui"]),
                .. BuildDevContainersAssets("osx-x64"),
            ],
            ["linux-x64"] =
            [
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "linux-x64",
                    AssetFileName: "pin-vault-v2.1.0-x86_64-unknown-linux-musl.tar.gz",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-x86_64-unknown-linux-musl.tar.gz",
                    ExpectedSha256: "bec47265ca7d84c6ef7cb6f3fb6c8f95062ae27dcc00cdcfd79acd1c8a44f628",
                    ArchiveKind: CompanionArchiveKind.TarGz,
                    ExtractedBinaryNames: ["pin-vault", "pin-vault-gui"]),
                CiRunnersLinuxX64Asset,
                .. BuildDevContainersAssets("linux-x64"),
            ],
            ["linux-arm64"] =
            [
                new(
                    ToolId: "pin-vault",
                    Version: PinVaultVersion,
                    Rid: "linux-arm64",
                    AssetFileName: "pin-vault-v2.1.0-aarch64-unknown-linux-musl.tar.gz",
                    DownloadUrl: $"{PinVaultReleaseBaseUrl}pin-vault-v2.1.0-aarch64-unknown-linux-musl.tar.gz",
                    ExpectedSha256: "299fa399d1548017b8262243ad4a074ebf5ba7d758020180a227c3c7e59f5efd",
                    ArchiveKind: CompanionArchiveKind.TarGz,
                    ExtractedBinaryNames: ["pin-vault", "pin-vault-gui"]),
                new(
                    ToolId: "self-hosted-ci-runners",
                    Version: CiRunnersVersion,
                    Rid: "linux-arm64",
                    AssetFileName: "ci-runners-linux-arm64",
                    DownloadUrl: $"{CiRunnersReleaseBaseUrl}ci-runners-linux-arm64",
                    ExpectedSha256: "bdd079a86e8166e809ecc1636744ccdbc4eda27823e04af9c0a8b2aed9e614d5",
                    ArchiveKind: CompanionArchiveKind.RawFile,
                    ExtractedBinaryNames: ["ci-runners"],
                    TargetRelativePath: "ci-runners"),
                .. BuildDevContainersAssets("linux-arm64"),
            ],
        };

    public static IReadOnlyList<CompanionAssetDescriptor> GetPinnedAssets(string rid)
    {
        var normalized = NormalizeRid(rid);
        if (!AssetsByRid.TryGetValue(normalized, out var assets))
        {
            throw new ArgumentException($"Unsupported companion toolchain RID '{rid}'.", nameof(rid));
        }

        return assets;
    }

    public static string NormalizeRid(string? rid)
    {
        var token = string.IsNullOrWhiteSpace(rid) ? CurrentHostRid() : rid.Trim().ToLowerInvariant();
        return token switch
        {
            "sovereign-x64" => "linux-x64",
            "sovereign-arm64" => "linux-arm64",
            "windows" => "win-x64",
            "linux" => "linux-x64",
            "macos" => "osx-arm64",
            _ => token,
        };
    }

    public static string CurrentHostRid()
    {
        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        }

        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.OSArchitecture == Architecture.X64 ? "osx-x64" : "osx-arm64";
        }

        return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    public static string ResolveStageDirectory(string repoRoot, string rid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        return Path.Combine(Path.GetFullPath(repoRoot), "artifacts", "runtime-bin", NormalizeRid(rid));
    }

    public static bool AreRequiredCompanionsStaged(string repoRoot, string rid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var normalized = NormalizeRid(rid);
        var stageDir = ResolveStageDirectory(repoRoot, normalized);
        if (!Directory.Exists(stageDir))
        {
            return false;
        }

        var isWin = normalized.StartsWith("win-", StringComparison.OrdinalIgnoreCase);
        var pinVault = Path.Combine(stageDir, isWin ? "pin-vault.exe" : "pin-vault");
        var pinVaultGui = Path.Combine(stageDir, isWin ? "pin-vault-gui.exe" : "pin-vault-gui");
        var devcontainerScript = Path.Combine(stageDir, "devcontainers", "devcontainer-orchestrator.sh");
        var devcontainerCompose = Path.Combine(stageDir, "devcontainers", "docker-compose.yml");

        if (!File.Exists(pinVault) || !File.Exists(pinVaultGui) || !File.Exists(devcontainerScript) || !File.Exists(devcontainerCompose))
        {
            return false;
        }

        if (string.Equals(normalized, "win-x64", StringComparison.OrdinalIgnoreCase))
        {
            var cmdShim = Path.Combine(stageDir, "ci-runners.cmd");
            var linuxSibling = Path.Combine(ResolveStageDirectory(repoRoot, "linux-x64"), "ci-runners");
            return (File.Exists(cmdShim) || File.Exists(Path.Combine(stageDir, "ci-runners.exe"))) && File.Exists(linuxSibling);
        }

        if (string.Equals(normalized, "osx-x64", StringComparison.OrdinalIgnoreCase))
        {
            // ci-runners does not publish a darwin-amd64 binary; return true only if a user-provided binary is present or when callers check IsCiRunnersSupportedForRid.
            return File.Exists(Path.Combine(stageDir, "ci-runners")) || !IsCiRunnersSupportedForRid(normalized);
        }

        return File.Exists(Path.Combine(stageDir, isWin ? "ci-runners.exe" : "ci-runners"));
    }

    public static bool IsCiRunnersSupportedForRid(string rid)
        => !string.Equals(NormalizeRid(rid), "osx-x64", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Parses a standard <c>SHA256SUMS.txt</c> / <c>sha256sums.txt</c> manifest without reflection.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith('#'))
            {
                continue;
            }

            var spaceIdx = rawLine.IndexOf(' ');
            if (spaceIdx <= 0)
            {
                continue;
            }

            var digest = rawLine[..spaceIdx].Trim().ToLowerInvariant();
            var filePart = rawLine[(spaceIdx + 1)..].Trim().TrimStart('*');
            var fileName = Path.GetFileName(filePart);
            if (digest.Length == 64 && !string.IsNullOrWhiteSpace(fileName))
            {
                map[fileName] = digest;
            }
        }

        return map;
    }

    public static void VerifySha256OrDeleteAndThrow(string filePath, string expectedSha256, string assetLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedSha256);

        string actual;
        using (var fs = File.OpenRead(filePath))
        {
            actual = Convert.ToHexStringLower(SHA256.HashData(fs));
        }

        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actual),
                Encoding.ASCII.GetBytes(expectedSha256.Trim().ToLowerInvariant())))
        {
            try
            {
                if (File.Exists(filePath))
                {
                    File.Delete(filePath);
                }
            }
            catch (IOException ex)
            {
                Trace.TraceWarning("Could not clean up temporary companion file: {0}", ex.Message);
            }

            throw new InvalidOperationException(
                $"SHA-256 verification failed for companion asset '{assetLabel}': expected '{expectedSha256.ToLowerInvariant()}', actual '{actual}'. Temp payload deleted.");
        }
    }

    public static async Task<int> RunCliAsync(
        string repoRoot,
        string[] args,
        TextWriter output,
        CancellationToken ct = default,
        HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        string? rid = null;
        var checkOnly = false;
        var force = false;
        var installUserBin = false;
        string? userBinOverride = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--rid" or "--platform" when i + 1 < args.Length:
                    rid = args[++i];
                    break;
                case "--check" or "--dry-run":
                    checkOnly = true;
                    break;
                case "--force":
                    force = true;
                    break;
                case "--install-user-bin":
                    installUserBin = true;
                    break;
                case "--user-bin-dir" when i + 1 < args.Length:
                    userBinOverride = args[++i];
                    installUserBin = true;
                    break;
                case "--help" or "-h":
                    await output.WriteLineAsync("usage: ensure-companions [--rid <win-x64|win-arm64|osx-arm64|osx-x64|linux-x64|linux-arm64>] [--install-user-bin] [--force] [--check]".AsMemory(), ct).ConfigureAwait(false);
                    return 0;
                default:
                    await output.WriteLineAsync($"Unknown argument '{args[i]}'. Expected --rid, --install-user-bin, --force, or --check.".AsMemory(), ct).ConfigureAwait(false);
                    return UsageExitCode;
            }
        }

        var targetRid = NormalizeRid(rid);
        if (checkOnly)
        {
            var staged = AreRequiredCompanionsStaged(repoRoot, targetRid);
            await output.WriteLineAsync(
                (staged
                    ? $"Companion binaries for '{targetRid}' are staged at {ResolveStageDirectory(repoRoot, targetRid)}."
                    : $"Companion binaries for '{targetRid}' are missing from {ResolveStageDirectory(repoRoot, targetRid)}.").AsMemory(),
                ct).ConfigureAwait(false);
            return staged ? 0 : 1;
        }

        var receipt = await EnsureStagedForRidAsync(
            repoRoot,
            targetRid,
            output,
            ct,
            httpClient: httpClient,
            installToUserBin: installUserBin,
            force: force,
            userBinDirectoryOverride: userBinOverride).ConfigureAwait(false);

        await output.WriteLineAsync(
            $"Staged {receipt.StagedFiles.Length} companion artifact(s) for '{receipt.Rid}' in {receipt.StageDirectory}.".AsMemory(),
            ct).ConfigureAwait(false);
        return 0;
    }

    /// <summary>
    /// Best-effort local host bootstrapper invoked during <c>intochat.cs local</c> preflight and dev startup.
    /// Never blocks offline launches if GitHub Releases is unreachable.
    /// </summary>
    public static async Task<CompanionStageReceipt?> EnsureHostCompanionsAsync(
        string repoRoot,
        TextWriter output,
        CancellationToken ct = default,
        HttpClient? httpClient = null,
        bool installToUserBin = true)
    {
        if (string.Equals(Environment.GetEnvironmentVariable(DisableAutoBootstrapEnvVar), "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Environment.GetEnvironmentVariable(DisableAutoBootstrapEnvVar), "true", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var rid = CurrentHostRid();
        try
        {
            return await EnsureStagedForRidAsync(
                repoRoot,
                rid,
                output,
                ct,
                httpClient: httpClient,
                installToUserBin: installToUserBin,
                force: false).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            await output.WriteLineAsync($"[companions] Offline or unreachable GitHub Releases ({ex.Message}); continuing with existing local binaries.".AsMemory(), ct).ConfigureAwait(false);
            return null;
        }
    }

    public static async Task<CompanionStageReceipt> EnsureStagedForRidAsync(
        string repoRoot,
        string rid,
        TextWriter? output = null,
        CancellationToken ct = default,
        HttpClient? httpClient = null,
        bool installToUserBin = false,
        bool force = false,
        string? userBinDirectoryOverride = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        var normalizedRid = NormalizeRid(rid);
        var assets = GetPinnedAssets(normalizedRid);
        var stageDir = ResolveStageDirectory(repoRoot, normalizedRid);
        Directory.CreateDirectory(stageDir);

        var ownsClient = httpClient is null;
        var client = httpClient ?? CreateDefaultHttpClient();
        var stagedFiles = new List<string>();

        try
        {
            foreach (var asset in assets)
            {
                var alreadyPresent = !force && IsAssetAlreadyExtracted(stageDir, asset);
                if (alreadyPresent)
                {
                    CollectExistingAssetPaths(stageDir, asset, stagedFiles);
                    continue;
                }

                if (output is not null)
                {
                    await output.WriteLineAsync($"[companions] Downloading {asset.ToolId} {asset.Version} ({asset.AssetFileName}) for {normalizedRid}...".AsMemory(), ct).ConfigureAwait(false);
                }

                var extracted = await DownloadVerifyAndStageAssetAsync(client, asset, stageDir, ct).ConfigureAwait(false);
                stagedFiles.AddRange(extracted);
            }

            // On win-x64, stage the linux-x64 ci-runners static binary for WSL2/Moby container execution and emit a seamless ci-runners.cmd wrapper.
            if (string.Equals(normalizedRid, "win-x64", StringComparison.OrdinalIgnoreCase))
            {
                var linuxStageDir = ResolveStageDirectory(repoRoot, "linux-x64");
                Directory.CreateDirectory(linuxStageDir);
                if (force || !IsAssetAlreadyExtracted(linuxStageDir, CiRunnersLinuxX64Asset))
                {
                    if (output is not null)
                    {
                        await output.WriteLineAsync($"[companions] Staging {CiRunnersLinuxX64Asset.AssetFileName} into artifacts/runtime-bin/linux-x64 for WSL2/Docker execution...".AsMemory(), ct).ConfigureAwait(false);
                    }

                    var linuxExtracted = await DownloadVerifyAndStageAssetAsync(client, CiRunnersLinuxX64Asset, linuxStageDir, ct).ConfigureAwait(false);
                    stagedFiles.AddRange(linuxExtracted);
                }
                else
                {
                    stagedFiles.Add(Path.Combine(linuxStageDir, "ci-runners"));
                }

                var winNativeExe = Path.Combine(stageDir, "ci-runners.exe");
                if (!File.Exists(winNativeExe))
                {
                    var cmdWrapper = Path.Combine(stageDir, "ci-runners.cmd");
                    await File.WriteAllTextAsync(cmdWrapper, BuildWindowsCiRunnersWrapperCmd(), Encoding.ASCII, ct).ConfigureAwait(false);
                    stagedFiles.Add(cmdWrapper);
                }
            }

            var installedUserBins = new List<string>();
            if (installToUserBin && string.Equals(normalizedRid, CurrentHostRid(), StringComparison.OrdinalIgnoreCase))
            {
                var userBinDir = !string.IsNullOrWhiteSpace(userBinDirectoryOverride)
                    ? Path.GetFullPath(userBinDirectoryOverride)
                    : ResolveDefaultUserBinDirectory();
                if (!string.IsNullOrWhiteSpace(userBinDir))
                {
                    Directory.CreateDirectory(userBinDir);
                    var isWin = normalizedRid.StartsWith("win-", StringComparison.OrdinalIgnoreCase);
                    string[] userCandidates = isWin
                        ? ["pin-vault.exe", "pin-vault-gui.exe", "ci-runners.exe", "ci-runners.cmd"]
                        : ["pin-vault", "pin-vault-gui", "ci-runners"];

                    foreach (var fileName in userCandidates)
                    {
                        var src = Path.Combine(stageDir, fileName);
                        if (!File.Exists(src))
                        {
                            continue;
                        }

                        var dst = Path.Combine(userBinDir, fileName);
                        if (force || !File.Exists(dst))
                        {
                            File.Copy(src, dst, overwrite: true);
                            if (!isWin)
                            {
                                OsBundleStage.SetExecutableIfPosix(dst);
                            }
                        }

                        installedUserBins.Add(dst);
                    }
                }
            }

            return new CompanionStageReceipt(
                normalizedRid,
                stageDir,
                stagedFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                installedUserBins.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        }
        finally
        {
            if (ownsClient)
            {
                client.Dispose();
            }
        }
    }

    public static string BuildWindowsCiRunnersWrapperCmd()
        => """
           @echo off
           setlocal
           docker inspect -f "{{.State.Running}}" ci-runners >nul 2>&1
           if %ERRORLEVEL% EQU 0 (
             docker exec -i ci-runners ci-runners %*
             exit /b %ERRORLEVEL%
           )
           set "LINUX_BIN=%~dp0..\linux-x64\ci-runners"
           if exist "%LINUX_BIN%" (
             for /f "usebackq delims=" %%P in (`wsl.exe wslpath -a "%LINUX_BIN%" 2^>nul`) do (
               wsl.exe -- "%%P" %*
               exit /b %ERRORLEVEL%
             )
           )
           echo {"ok":false,"exit_code":127,"detail":"ci-runners container is not running and WSL2 fallback was unavailable."}
           exit /b 127
           """.Replace("\n", "\r\n", StringComparison.Ordinal).Replace("\r\r\n", "\r\n", StringComparison.Ordinal) + "\r\n";

    public static string? ResolveDefaultUserBinDirectory(bool? isWindowsOverride = null, string? localAppDataOverride = null, string? userProfileOverride = null)
    {
        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        if (isWindows)
        {
            var localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(localAppData) ? null : Path.Combine(localAppData, "pin-vault", "bin");
        }

        var home = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, ".local", "bin");
    }

    internal static async Task<string[]> DownloadVerifyAndStageAssetAsync(
        HttpClient client,
        CompanionAssetDescriptor asset,
        string stageDir,
        CancellationToken ct)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"intochat-companion-{Guid.NewGuid():N}-{asset.AssetFileName}");
        try
        {
            using (var resp = await client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                await using var netStream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var fileStream = File.Create(tempFile);
                await netStream.CopyToAsync(fileStream, ct).ConfigureAwait(false);
            }

            VerifySha256OrDeleteAndThrow(tempFile, asset.ExpectedSha256, asset.AssetFileName);
            return await ExtractVerifiedAssetAsync(tempFile, asset, stageDir, ct).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
            catch (IOException ex)
            {
                Trace.TraceWarning("Could not clean up temporary companion file: {0}", ex.Message);
            }
        }
    }

    internal static async Task<string[]> ExtractVerifiedAssetAsync(
        string verifiedTempFile,
        CompanionAssetDescriptor asset,
        string stageDir,
        CancellationToken ct)
    {
        Directory.CreateDirectory(stageDir);
        var staged = new List<string>();
        var isPosixTarget = !asset.Rid.StartsWith("win-", StringComparison.OrdinalIgnoreCase);

        if (asset.ArchiveKind == CompanionArchiveKind.RawFile)
        {
            var rel = string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath;
            var dest = Path.Combine(stageDir, rel.Replace('/', Path.DirectorySeparatorChar));
            var destParent = Path.GetDirectoryName(dest);
            if (!string.IsNullOrWhiteSpace(destParent))
            {
                Directory.CreateDirectory(destParent);
            }

            if (rel.EndsWith(".sh", StringComparison.OrdinalIgnoreCase) || rel.EndsWith(".yml", StringComparison.OrdinalIgnoreCase))
            {
                var normalizedText = (await File.ReadAllTextAsync(verifiedTempFile, ct).ConfigureAwait(false))
                    .Replace("\r\n", "\n", StringComparison.Ordinal);
                await File.WriteAllTextAsync(dest, normalizedText, Utf8NoBom, ct).ConfigureAwait(false);
            }
            else
            {
                File.Copy(verifiedTempFile, dest, overwrite: true);
            }

            if (isPosixTarget || rel.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
            {
                OsBundleStage.SetExecutableIfPosix(dest);
            }

            staged.Add(dest);
            return [.. staged];
        }

        var wanted = new HashSet<string>(asset.ExtractedBinaryNames, StringComparer.OrdinalIgnoreCase);

        if (asset.ArchiveKind == CompanionArchiveKind.Zip)
        {
            await using var fs = File.OpenRead(verifiedTempFile);
            using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                var fileName = Path.GetFileName(entry.FullName);
                if (string.IsNullOrWhiteSpace(fileName) || !wanted.Contains(fileName))
                {
                    continue;
                }

                var dest = Path.Combine(stageDir, fileName);
                await using var entryStream = entry.Open();
                await using var outStream = File.Create(dest);
                await entryStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
                staged.Add(dest);
            }
        }
        else if (asset.ArchiveKind == CompanionArchiveKind.TarGz)
        {
            await using var fs = File.OpenRead(verifiedTempFile);
            await using var gz = new GZipStream(fs, CompressionMode.Decompress);
            await using var tar = new TarReader(gz);
            while (await tar.GetNextEntryAsync(copyData: false, ct).ConfigureAwait(false) is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                {
                    continue;
                }

                var fileName = Path.GetFileName(entry.Name);
                if (string.IsNullOrWhiteSpace(fileName) || !wanted.Contains(fileName))
                {
                    continue;
                }

                var dest = Path.Combine(stageDir, fileName);
                if (entry.DataStream is not null)
                {
                    await using var outStream = File.Create(dest);
                    await entry.DataStream.CopyToAsync(outStream, ct).ConfigureAwait(false);
                }
                else
                {
                    await File.WriteAllBytesAsync(dest, [], ct).ConfigureAwait(false);
                }

                if (isPosixTarget)
                {
                    OsBundleStage.SetExecutableIfPosix(dest);
                }

                staged.Add(dest);
            }
        }

        var missing = wanted.Where(w => !staged.Any(s => string.Equals(Path.GetFileName(s), w, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (missing.Length > 0)
        {
            throw new InvalidOperationException(
                $"Archive '{asset.AssetFileName}' did not contain expected binary '{string.Join(", ", missing)}'.");
        }

        return [.. staged];
    }

    private static CompanionAssetDescriptor[] BuildDevContainersAssets(string rid) =>
    [
        new(
            ToolId: "agent-devcontainers-orchestrator",
            Version: DevContainersVersion,
            Rid: rid,
            AssetFileName: "devcontainer-orchestrator.sh",
            DownloadUrl: $"{DevContainersReleaseBaseUrl}devcontainer-orchestrator.sh",
            ExpectedSha256: "b29c6adb105f561baab124bc122081a8515be9347b028984a294b01c77a87840",
            ArchiveKind: CompanionArchiveKind.RawFile,
            ExtractedBinaryNames: ["devcontainer-orchestrator.sh"],
            TargetRelativePath: "devcontainers/devcontainer-orchestrator.sh"),
        new(
            ToolId: "agent-devcontainers-orchestrator",
            Version: DevContainersVersion,
            Rid: rid,
            AssetFileName: "docker-compose.yml",
            DownloadUrl: $"{DevContainersReleaseBaseUrl}docker-compose.yml",
            ExpectedSha256: "4dc30c5b9290350b8456eef8f0c6d94d8c5a5a52268dd71bb25378b025209a9d",
            ArchiveKind: CompanionArchiveKind.RawFile,
            ExtractedBinaryNames: ["docker-compose.yml"],
            TargetRelativePath: "devcontainers/docker-compose.yml"),
    ];

    private static bool IsAssetAlreadyExtracted(string stageDir, CompanionAssetDescriptor asset)
    {
        if (asset.ArchiveKind == CompanionArchiveKind.RawFile)
        {
            var rel = string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath;
            var dest = Path.Combine(stageDir, rel.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(dest);
        }

        return asset.ExtractedBinaryNames.All(name => File.Exists(Path.Combine(stageDir, name)));
    }

    private static void CollectExistingAssetPaths(string stageDir, CompanionAssetDescriptor asset, List<string> target)
    {
        if (asset.ArchiveKind == CompanionArchiveKind.RawFile)
        {
            var rel = string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath;
            target.Add(Path.Combine(stageDir, rel.Replace('/', Path.DirectorySeparatorChar)));
            return;
        }

        foreach (var name in asset.ExtractedBinaryNames)
        {
            target.Add(Path.Combine(stageDir, name));
        }
    }

    private static HttpClient CreateDefaultHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("IntoChat-OS-CompanionBootstrap/1.0");
        return client;
    }
}
