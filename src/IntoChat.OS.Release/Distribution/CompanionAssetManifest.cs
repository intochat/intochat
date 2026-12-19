using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IntoChat.OS.Release.Distribution;

[JsonConverter(typeof(JsonStringEnumConverter<CompanionArchiveKind>))]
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

public static class CompanionAssetManifest
{
    private const string ResourceName = "IntoChat.OS.Release.Distribution.companion-toolchain.json";
    private static readonly Lazy<IReadOnlyDictionary<string, CompanionAssetDescriptor[]>> LoadedAssets = new(LoadManifest);

    public static CompanionAssetDescriptor CiRunnersLinuxX64Asset
        => GetPinnedAssets("linux-x64").First(static a => a.ToolId == "self-hosted-ci-runners");

    public static IReadOnlyList<CompanionAssetDescriptor> GetPinnedAssets(string rid)
    {
        var normalized = NormalizeRid(rid);
        return LoadedAssets.Value.TryGetValue(normalized, out var assets)
            ? assets
            : throw new ArgumentException($"Unsupported companion toolchain RID '{rid}'.", nameof(rid));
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
        if (!Directory.Exists(stageDir)) { return false; }

        var isWin = normalized.StartsWith("win-", StringComparison.OrdinalIgnoreCase);
        var hasCore = File.Exists(Path.Combine(stageDir, isWin ? "pin-vault.exe" : "pin-vault"))
            && File.Exists(Path.Combine(stageDir, isWin ? "pin-vault-gui.exe" : "pin-vault-gui"))
            && File.Exists(Path.Combine(stageDir, "devcontainers", "devcontainer-orchestrator.sh"))
            && File.Exists(Path.Combine(stageDir, "devcontainers", "docker-compose.yml"));
        if (!hasCore) { return false; }

        return normalized.ToLowerInvariant() switch
        {
            "win-x64" => (File.Exists(Path.Combine(stageDir, "ci-runners.cmd")) || File.Exists(Path.Combine(stageDir, "ci-runners.exe")))
                && File.Exists(Path.Combine(ResolveStageDirectory(repoRoot, "linux-x64"), "ci-runners")),
            "osx-x64" => File.Exists(Path.Combine(stageDir, "ci-runners")) || !IsCiRunnersSupportedForRid(normalized),
            _ => File.Exists(Path.Combine(stageDir, isWin ? "ci-runners.exe" : "ci-runners")),
        };
    }

    public static bool IsCiRunnersSupportedForRid(string rid)
        => !string.Equals(NormalizeRid(rid), "osx-x64", StringComparison.OrdinalIgnoreCase);

    public static string? ResolveDefaultUserBinDirectory(bool? isWindowsOverride = null, string? localAppDataOverride = null, string? userProfileOverride = null)
    {
        if (isWindowsOverride ?? OperatingSystem.IsWindows())
        {
            var localAppData = localAppDataOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return string.IsNullOrWhiteSpace(localAppData) ? null : Path.Combine(localAppData, "pin-vault", "bin");
        }

        var home = userProfileOverride ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(home) ? null : Path.Combine(home, ".local", "bin");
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

    private static IReadOnlyDictionary<string, CompanionAssetDescriptor[]> LoadManifest()
    {
        using var stream = typeof(CompanionAssetManifest).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Missing embedded manifest resource '{ResourceName}'.");
        var doc = JsonSerializer.Deserialize(stream, ReleaseJsonContext.Default.CompanionToolchainManifestDocument)
            ?? throw new InvalidOperationException("Companion toolchain manifest deserialized to null.");

        var result = new Dictionary<string, CompanionAssetDescriptor[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rid, entries) in doc.ByRid)
        {
            result[rid] = [.. entries.Concat(doc.DevContainers).Select(e => ToDescriptor(rid, e))];
        }

        return result;
    }

    private static CompanionAssetDescriptor ToDescriptor(string rid, CompanionToolchainAssetEntry entry)
        => new(entry.ToolId, entry.Version, rid, entry.AssetFileName, entry.DownloadUrl, entry.ExpectedSha256, entry.ArchiveKind, entry.ExtractedBinaryNames, entry.TargetRelativePath);
}
