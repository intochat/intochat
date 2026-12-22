using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

public static class PinVaultBinaryResolver
{
    public const string PinVaultBinaryConfigKey = "IntoChatOS:Secrets:PinVault:BinaryPath";
    public const string PinVaultGuiBinaryConfigKey = "IntoChatOS:Secrets:PinVault:GuiBinaryPath";
    public const string PinVaultHomeConfigKey = "IntoChatOS:Secrets:PinVault:Home";
    public const string CiRunnersBinaryConfigKey = "IntoChatOS:Modules:ci-runners:Options:BinaryPath";
    public const string PinVaultBinaryEnvVar = "PIN_VAULT_BIN";
    public const string PinVaultGuiBinaryEnvVar = "PIN_VAULT_GUI_BIN";
    public const string PinVaultHomeEnvVar = "PIN_VAULT_HOME";
    public const string CiRunnersBinaryEnvVar = "CI_RUNNERS_BIN";

    public static string? ResolveCli(IConfiguration? configuration = null, Func<string, bool>? fileExists = null)
        => ResolveExecutable("pin-vault", configuration?[PinVaultBinaryConfigKey], Environment.GetEnvironmentVariable(PinVaultBinaryEnvVar), fileExists);

    public static string? ResolveGui(IConfiguration? configuration = null, Func<string, bool>? fileExists = null)
        => ResolveExecutable("pin-vault-gui", configuration?[PinVaultGuiBinaryConfigKey], Environment.GetEnvironmentVariable(PinVaultGuiBinaryEnvVar), fileExists);

    public static string? ResolveCompanionExecutable(
        string baseName,
        IConfiguration? configuration = null,
        Func<string, bool>? fileExists = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        var trimmed = baseName.Trim();
        var (configKey, envVar) = trimmed.ToLowerInvariant() switch
        {
            "pin-vault" => (PinVaultBinaryConfigKey, PinVaultBinaryEnvVar),
            "pin-vault-gui" => (PinVaultGuiBinaryConfigKey, PinVaultGuiBinaryEnvVar),
            "ci-runners" => (CiRunnersBinaryConfigKey, CiRunnersBinaryEnvVar),
            _ => ($"IntoChatOS:Companions:{trimmed}:BinaryPath", $"{trimmed.Replace('-', '_').ToUpperInvariant()}_BIN"),
        };

        return ResolveExecutable(trimmed, configuration?[configKey], Environment.GetEnvironmentVariable(envVar), fileExists);
    }

    public static string ResolvePinVaultHome(IConfiguration? configuration = null)
    {
        var configured = configuration?[PinVaultHomeConfigKey]?.Trim()
            ?? Environment.GetEnvironmentVariable(PinVaultHomeEnvVar)?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(localAppData))
            {
                return Path.Combine(localAppData, "pin-vault");
            }
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !string.IsNullOrWhiteSpace(userProfile)
            ? Path.Combine(userProfile, ".local", "share", "pin-vault")
            : "/var/lib/intochat/pin-vault";
    }

    public static IReadOnlyList<string> GetCandidatePaths(
        string baseName,
        bool isWindows,
        bool isMacOs,
        string? localAppData = null,
        string? appBaseDirectory = null,
        string? userProfile = null,
        string? pathEnvironment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseName);
        var candidates = new List<string>();
        var appBase = string.IsNullOrWhiteSpace(appBaseDirectory) ? AppContext.BaseDirectory : appBaseDirectory;
        var rid = DetectPlatformRid(isWindows, isMacOs);

        if (isWindows)
        {
            AppendWindowsCandidates(candidates, baseName, localAppData, appBase, rid, pathEnvironment);
            return candidates;
        }

        AppendPosixCandidates(candidates, baseName, isMacOs, appBase, rid, userProfile, pathEnvironment);
        return candidates;
    }

    private static void AppendWindowsCandidates(
        List<string> candidates,
        string baseName,
        string? localAppData,
        string? appBase,
        string rid,
        string? pathEnvironment)
    {
        var hasExt = baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || baseName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var exeName = hasExt ? baseName : $"{baseName}.exe";
        var cmdName = hasExt ? null : $"{baseName}.cmd";

        var effectiveLocal = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        AddIfBase(candidates, effectiveLocal is null ? null : Path.Combine(effectiveLocal, "pin-vault", "bin"), exeName, cmdName);
        AddIfBase(candidates, string.IsNullOrWhiteSpace(appBase) ? null : Path.Combine(appBase, "runtime", "bin"), exeName, cmdName);
        AppendRepoRuntimeBinCandidates(candidates, appBase, rid, exeName, cmdName);
        AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), exeName, ';', cmdName);
    }

    private static void AppendPosixCandidates(
        List<string> candidates,
        string baseName,
        bool isMacOs,
        string? appBase,
        string rid,
        string? userProfile,
        string? pathEnvironment)
    {
        if (isMacOs)
        {
            candidates.Add($"/Applications/PinVault.app/Contents/MacOS/{baseName}");
            candidates.Add($"/opt/homebrew/bin/{baseName}");
        }

        candidates.Add($"/usr/local/bin/{baseName}");
        if (!isMacOs)
        {
            candidates.Add($"/usr/bin/{baseName}");
        }

        var effectiveHome = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddIfBase(candidates, string.IsNullOrWhiteSpace(effectiveHome) ? null : Path.Combine(effectiveHome, ".local", "bin"), baseName, null);
        AddIfBase(candidates, string.IsNullOrWhiteSpace(appBase) ? null : Path.Combine(appBase, "runtime", "bin"), baseName, null);
        AppendRepoRuntimeBinCandidates(candidates, appBase, rid, baseName, null);
        AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), baseName, ':');
    }

    private static void AddIfBase(List<string> candidates, string? directory, string primaryName, string? alternateName)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        candidates.Add(Path.Combine(directory, primaryName));
        if (alternateName is not null)
        {
            candidates.Add(Path.Combine(directory, alternateName));
        }
    }

    private static string? ResolveExecutable(string baseName, string? configuredPath, string? envPath, Func<string, bool>? fileExists)
    {
        var exists = fileExists ?? File.Exists;
        if (!string.IsNullOrWhiteSpace(configuredPath) && exists(configuredPath.Trim()))
        {
            return configuredPath.Trim();
        }

        if (!string.IsNullOrWhiteSpace(envPath) && exists(envPath.Trim()))
        {
            return envPath.Trim();
        }

        foreach (var candidate in GetCandidatePaths(baseName, OperatingSystem.IsWindows(), OperatingSystem.IsMacOS()))
        {
            if (exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string DetectPlatformRid(bool isWindows, bool isMacOs)
    {
        var isArm64 = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        if (isWindows) { return isArm64 ? "win-arm64" : "win-x64"; }
        if (isMacOs) { return isArm64 ? "osx-arm64" : "osx-x64"; }
        return isArm64 ? "linux-arm64" : "linux-x64";
    }

    private static void AppendRepoRuntimeBinCandidates(List<string> candidates, string? appBase, string rid, string primaryName, string? alternateName)
    {
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in new[] { appBase, System.IO.Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            ScanParentDirectories(start, rid, primaryName, alternateName, candidates, seenRoots);
        }
    }

    private static void ScanParentDirectories(
        string start,
        string rid,
        string primaryName,
        string? alternateName,
        List<string> candidates,
        HashSet<string> seenRoots)
    {
        try
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var runtimeBin = Path.Combine(dir.FullName, "artifacts", "runtime-bin", rid);
                var slnx = Path.Combine(dir.FullName, "Intochat.OS.slnx");
                if ((File.Exists(slnx) || System.IO.Directory.Exists(runtimeBin)) && seenRoots.Add(dir.FullName))
                {
                    AddIfBase(candidates, runtimeBin, primaryName, alternateName);
                }

                if (File.Exists(slnx))
                {
                    break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Trace.TraceWarning("Skipping inaccessible companion search path '{0}': {1}", start, ex.Message);
        }
    }

    private static void AppendPathEntries(List<string> candidates, string? pathEnv, string exeName, char separator, string? alternateName = null)
    {
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return;
        }

        foreach (var dir in pathEnv.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var clean = dir.Trim('"');
            if (clean.Length > 0)
            {
                AddIfBase(candidates, clean, exeName, alternateName);
            }
        }
    }
}
