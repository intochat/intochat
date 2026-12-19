using System.Text;

namespace IntoChat.OS.Release.Distribution;

public static class CompanionToolchainBootstrap
{
    public const int UsageExitCode = 2;
    public const string PinVaultVersion = "v2.1.0";
    public const string CiRunnersVersion = "v1.1.0";
    public const string DevContainersVersion = "v1.2.0";
    public const string DisableAutoBootstrapEnvVar = "INTOCHAT_SKIP_COMPANION_BOOTSTRAP";

    public static IReadOnlyList<CompanionAssetDescriptor> GetPinnedAssets(string rid) => CompanionAssetManifest.GetPinnedAssets(rid);
    public static string NormalizeRid(string? rid) => CompanionAssetManifest.NormalizeRid(rid);
    public static string CurrentHostRid() => CompanionAssetManifest.CurrentHostRid();
    public static string ResolveStageDirectory(string repoRoot, string rid) => CompanionAssetManifest.ResolveStageDirectory(repoRoot, rid);
    public static bool AreRequiredCompanionsStaged(string repoRoot, string rid) => CompanionAssetManifest.AreRequiredCompanionsStaged(repoRoot, rid);
    public static bool IsCiRunnersSupportedForRid(string rid) => CompanionAssetManifest.IsCiRunnersSupportedForRid(rid);
    public static string BuildWindowsCiRunnersWrapperCmd() => CompanionAssetManifest.BuildWindowsCiRunnersWrapperCmd();
    public static string? ResolveDefaultUserBinDirectory(bool? isWindowsOverride = null, string? localAppDataOverride = null, string? userProfileOverride = null)
        => CompanionAssetManifest.ResolveDefaultUserBinDirectory(isWindowsOverride, localAppDataOverride, userProfileOverride);

    public static IReadOnlyDictionary<string, string> ParseSha256Sums(string content) => CompanionDownloader.ParseSha256Sums(content);
    public static void VerifySha256OrDeleteAndThrow(string filePath, string expectedSha256, string assetLabel)
        => CompanionDownloader.VerifySha256OrDeleteAndThrow(filePath, expectedSha256, assetLabel);

    internal static Task<string[]> DownloadVerifyAndStageAssetAsync(HttpClient client, CompanionAssetDescriptor asset, string stageDir, CancellationToken ct)
        => CompanionDownloader.DownloadVerifyAndStageAssetAsync(client, asset, stageDir, ct);

    public static async Task<int> RunCliAsync(string repoRoot, string[] args, TextWriter output, CancellationToken ct = default, HttpClient? httpClient = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);

        if (!TryParseCliArgs(args, out var opts, out var help, out var error))
        {
            await output.WriteLineAsync(error.AsMemory(), ct).ConfigureAwait(false);
            return UsageExitCode;
        }

        if (help)
        {
            await output.WriteLineAsync("usage: ensure-companions [--rid <win-x64|win-arm64|osx-arm64|osx-x64|linux-x64|linux-arm64>] [--install-user-bin] [--force] [--check]".AsMemory(), ct).ConfigureAwait(false);
            return 0;
        }

        return await ExecuteCliAsync(repoRoot, opts, output, ct, httpClient).ConfigureAwait(false);
    }

    public static async Task<CompanionStageReceipt?> EnsureHostCompanionsAsync(string repoRoot, TextWriter output, CancellationToken ct = default, HttpClient? httpClient = null, bool installToUserBin = true)
    {
        var skip = Environment.GetEnvironmentVariable(DisableAutoBootstrapEnvVar);
        if (string.Equals(skip, "1", StringComparison.OrdinalIgnoreCase) || string.Equals(skip, "true", StringComparison.OrdinalIgnoreCase)) { return null; }

        try { return await EnsureStagedForRidAsync(repoRoot, CurrentHostRid(), output, ct, httpClient, installToUserBin).ConfigureAwait(false); }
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
        var stageDir = ResolveStageDirectory(repoRoot, normalizedRid);
        Directory.CreateDirectory(stageDir);

        var client = httpClient ?? CompanionDownloader.DefaultFactory.CreateClient(CompanionDownloader.CompanionHttpClientName);
        var stagedFiles = await StageRidAssetsAsync(client, normalizedRid, stageDir, force, output, ct).ConfigureAwait(false);
        if (string.Equals(normalizedRid, "win-x64", StringComparison.OrdinalIgnoreCase))
        {
            await StageWindowsLinuxCiRunnerSiblingAsync(repoRoot, stageDir, client, force, output, stagedFiles, ct).ConfigureAwait(false);
        }

        var installed = installToUserBin && string.Equals(normalizedRid, CurrentHostRid(), StringComparison.OrdinalIgnoreCase)
            ? InstallToUserBin(stageDir, normalizedRid, force, userBinDirectoryOverride)
            : [];
        return new CompanionStageReceipt(normalizedRid, stageDir, [.. stagedFiles.Distinct(StringComparer.OrdinalIgnoreCase)], [.. installed.Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private static async Task<int> ExecuteCliAsync(string repoRoot, (string? Rid, bool CheckOnly, bool Force, bool InstallUserBin, string? UserBinOverride) opts, TextWriter output, CancellationToken ct, HttpClient? httpClient)
    {
        var targetRid = NormalizeRid(opts.Rid);
        if (opts.CheckOnly)
        {
            var staged = AreRequiredCompanionsStaged(repoRoot, targetRid);
            var msg = staged ? $"Companion binaries for '{targetRid}' are staged at {ResolveStageDirectory(repoRoot, targetRid)}." : $"Companion binaries for '{targetRid}' are missing from {ResolveStageDirectory(repoRoot, targetRid)}.";
            await output.WriteLineAsync(msg.AsMemory(), ct).ConfigureAwait(false);
            return staged ? 0 : 1;
        }

        var receipt = await EnsureStagedForRidAsync(repoRoot, targetRid, output, ct, httpClient, opts.InstallUserBin, opts.Force, opts.UserBinOverride).ConfigureAwait(false);
        await output.WriteLineAsync($"Staged {receipt.StagedFiles.Length} companion artifact(s) for '{receipt.Rid}' in {receipt.StageDirectory}.".AsMemory(), ct).ConfigureAwait(false);
        return 0;
    }

    private static async Task<List<string>> StageRidAssetsAsync(HttpClient client, string rid, string stageDir, bool force, TextWriter? output, CancellationToken ct)
    {
        var staged = new List<string>();
        foreach (var asset in GetPinnedAssets(rid))
        {
            if (!force && IsAssetAlreadyExtracted(stageDir, asset)) { CollectExistingAssetPaths(stageDir, asset, staged); continue; }
            if (output is not null) { await output.WriteLineAsync($"[companions] Downloading {asset.ToolId} {asset.Version} ({asset.AssetFileName}) for {rid}...".AsMemory(), ct).ConfigureAwait(false); }
            staged.AddRange(await DownloadVerifyAndStageAssetAsync(client, asset, stageDir, ct).ConfigureAwait(false));
        }

        return staged;
    }

    private static async Task StageWindowsLinuxCiRunnerSiblingAsync(string repoRoot, string winStageDir, HttpClient client, bool force, TextWriter? output, List<string> stagedFiles, CancellationToken ct)
    {
        var linuxStageDir = ResolveStageDirectory(repoRoot, "linux-x64");
        Directory.CreateDirectory(linuxStageDir);
        var asset = CompanionAssetManifest.CiRunnersLinuxX64Asset;
        if (force || !IsAssetAlreadyExtracted(linuxStageDir, asset))
        {
            if (output is not null) { await output.WriteLineAsync($"[companions] Staging {asset.AssetFileName} into artifacts/runtime-bin/linux-x64 for WSL2/Docker execution...".AsMemory(), ct).ConfigureAwait(false); }
            stagedFiles.AddRange(await DownloadVerifyAndStageAssetAsync(client, asset, linuxStageDir, ct).ConfigureAwait(false));
        }
        else { stagedFiles.Add(Path.Combine(linuxStageDir, "ci-runners")); }

        if (!File.Exists(Path.Combine(winStageDir, "ci-runners.exe")))
        {
            var cmdWrapper = Path.Combine(winStageDir, "ci-runners.cmd");
            await File.WriteAllTextAsync(cmdWrapper, BuildWindowsCiRunnersWrapperCmd(), Encoding.ASCII, ct).ConfigureAwait(false);
            stagedFiles.Add(cmdWrapper);
        }
    }

    private static List<string> InstallToUserBin(string stageDir, string rid, bool force, string? overrideDir)
    {
        var userBinDir = !string.IsNullOrWhiteSpace(overrideDir) ? Path.GetFullPath(overrideDir) : ResolveDefaultUserBinDirectory();
        if (string.IsNullOrWhiteSpace(userBinDir)) { return []; }
        Directory.CreateDirectory(userBinDir);
        var isWin = rid.StartsWith("win-", StringComparison.OrdinalIgnoreCase);
        string[] candidates = isWin ? ["pin-vault.exe", "pin-vault-gui.exe", "ci-runners.exe", "ci-runners.cmd"] : ["pin-vault", "pin-vault-gui", "ci-runners"];
        var installed = new List<string>();
        foreach (var fileName in candidates)
        {
            var src = Path.Combine(stageDir, fileName);
            if (!File.Exists(src)) { continue; }
            var dst = Path.Combine(userBinDir, fileName);
            if (force || !File.Exists(dst)) { File.Copy(src, dst, overwrite: true); if (!isWin) { CompanionArchiveExtractor.SetExecutableIfPosix(dst); } }
            installed.Add(dst);
        }

        return installed;
    }

    private static bool TryParseCliArgs(string[] args, out (string? Rid, bool CheckOnly, bool Force, bool InstallUserBin, string? UserBinOverride) opts, out bool help, out string error)
    {
        string? rid = null; string? userBin = null; bool check = false; bool force = false; bool install = false; help = false; error = string.Empty;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--rid" or "--platform" when i + 1 < args.Length: rid = args[++i]; break;
                case "--check" or "--dry-run": check = true; break;
                case "--force": force = true; break;
                case "--install-user-bin": install = true; break;
                case "--user-bin-dir" when i + 1 < args.Length: userBin = args[++i]; install = true; break;
                case "--help" or "-h": help = true; opts = default; return true;
                default: error = $"Unknown argument '{args[i]}'. Expected --rid, --install-user-bin, --force, or --check."; opts = default; return false;
            }
        }

        opts = (rid, check, force, install, userBin);
        return true;
    }

    private static bool IsAssetAlreadyExtracted(string stageDir, CompanionAssetDescriptor asset)
        => asset.ArchiveKind == CompanionArchiveKind.RawFile
            ? File.Exists(Path.Combine(stageDir, (string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath).Replace('/', Path.DirectorySeparatorChar)))
            : asset.ExtractedBinaryNames.All(name => File.Exists(Path.Combine(stageDir, name)));

    private static void CollectExistingAssetPaths(string stageDir, CompanionAssetDescriptor asset, List<string> target)
    {
        if (asset.ArchiveKind == CompanionArchiveKind.RawFile)
        {
            target.Add(Path.Combine(stageDir, (string.IsNullOrWhiteSpace(asset.TargetRelativePath) ? asset.AssetFileName : asset.TargetRelativePath).Replace('/', Path.DirectorySeparatorChar)));
            return;
        }

        foreach (var name in asset.ExtractedBinaryNames) { target.Add(Path.Combine(stageDir, name)); }
    }
}
