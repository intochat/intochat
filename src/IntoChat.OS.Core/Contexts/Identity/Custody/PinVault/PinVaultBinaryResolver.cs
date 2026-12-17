using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Resolves <c>pin-vault</c>, <c>pin-vault-gui</c>, and companion binaries (such as <c>ci-runners</c>) across Windows, macOS, and Linux.
/// Checks explicit configuration/environment overrides first, then repo-staged <c>artifacts/runtime-bin/&lt;rid&gt;</c>,
/// platform-standard installation paths, and <c>PATH</c>.
/// </summary>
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
        => ResolveExecutable(
            baseName: "pin-vault",
            configuredPath: configuration?[PinVaultBinaryConfigKey],
            envPath: Environment.GetEnvironmentVariable(PinVaultBinaryEnvVar),
            fileExists: fileExists);

    public static string? ResolveGui(IConfiguration? configuration = null, Func<string, bool>? fileExists = null)
        => ResolveExecutable(
            baseName: "pin-vault-gui",
            configuredPath: configuration?[PinVaultGuiBinaryConfigKey],
            envPath: Environment.GetEnvironmentVariable(PinVaultGuiBinaryEnvVar),
            fileExists: fileExists);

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

        return ResolveExecutable(
            baseName: trimmed,
            configuredPath: configuration?[configKey],
            envPath: Environment.GetEnvironmentVariable(envVar),
            fileExists: fileExists);
    }

    public static string ResolvePinVaultHome(IConfiguration? configuration = null)
    {
        var configured = configuration?[PinVaultHomeConfigKey]?.Trim();
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var env = Environment.GetEnvironmentVariable(PinVaultHomeEnvVar)?.Trim();
        if (!string.IsNullOrWhiteSpace(env))
        {
            return Path.GetFullPath(env);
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
        var hasWindowsExt = baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || baseName.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase);
        var exeName = isWindows && !hasWindowsExt
            ? $"{baseName}.exe"
            : baseName;
        var cmdName = isWindows && !hasWindowsExt
            ? $"{baseName}.cmd"
            : null;

        var candidates = new List<string>();
        var appBase = string.IsNullOrWhiteSpace(appBaseDirectory) ? AppContext.BaseDirectory : appBaseDirectory;
        var rid = DetectPlatformRid(isWindows, isMacOs);

        if (isWindows)
        {
            var effectiveLocalAppData = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(effectiveLocalAppData))
            {
                candidates.Add(Path.Combine(effectiveLocalAppData, "pin-vault", "bin", exeName));
                if (cmdName is not null)
                {
                    candidates.Add(Path.Combine(effectiveLocalAppData, "pin-vault", "bin", cmdName));
                }
            }

            if (!string.IsNullOrWhiteSpace(appBase))
            {
                candidates.Add(Path.Combine(appBase, "runtime", "bin", exeName));
                if (cmdName is not null)
                {
                    candidates.Add(Path.Combine(appBase, "runtime", "bin", cmdName));
                }
            }

            AppendRepoRuntimeBinCandidates(candidates, appBase, rid, exeName, cmdName);
            AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), exeName, ';', cmdName);
            return candidates;
        }

        if (isMacOs)
        {
            candidates.Add($"/Applications/PinVault.app/Contents/MacOS/{baseName}");
            candidates.Add($"/opt/homebrew/bin/{baseName}");
            candidates.Add($"/usr/local/bin/{baseName}");
            var effectiveMacHome = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(effectiveMacHome))
            {
                candidates.Add(Path.Combine(effectiveMacHome, ".local", "bin", baseName));
            }

            if (!string.IsNullOrWhiteSpace(appBase))
            {
                candidates.Add(Path.Combine(appBase, "runtime", "bin", baseName));
            }

            AppendRepoRuntimeBinCandidates(candidates, appBase, rid, baseName, alternateName: null);
            AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), baseName, ':');
            return candidates;
        }

        candidates.Add($"/usr/local/bin/{baseName}");
        candidates.Add($"/usr/bin/{baseName}");
        var effectiveHome = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(effectiveHome))
        {
            candidates.Add(Path.Combine(effectiveHome, ".local", "bin", baseName));
        }

        if (!string.IsNullOrWhiteSpace(appBase))
        {
            candidates.Add(Path.Combine(appBase, "runtime", "bin", baseName));
        }

        AppendRepoRuntimeBinCandidates(candidates, appBase, rid, baseName, alternateName: null);
        AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), baseName, ':');
        return candidates;
    }

    private static string? ResolveExecutable(
        string baseName,
        string? configuredPath,
        string? envPath,
        Func<string, bool>? fileExists)
    {
        var exists = fileExists ?? File.Exists;

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var trimmed = configuredPath.Trim();
            if (exists(trimmed))
            {
                return trimmed;
            }
        }

        if (!string.IsNullOrWhiteSpace(envPath))
        {
            var trimmed = envPath.Trim();
            if (exists(trimmed))
            {
                return trimmed;
            }
        }

        var candidates = GetCandidatePaths(
            baseName,
            isWindows: OperatingSystem.IsWindows(),
            isMacOs: OperatingSystem.IsMacOS());

        foreach (var candidate in candidates)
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
        if (isWindows)
        {
            return isArm64 ? "win-arm64" : "win-x64";
        }

        if (isMacOs)
        {
            return isArm64 ? "osx-arm64" : "osx-x64";
        }

        return isArm64 ? "linux-arm64" : "linux-x64";
    }

    private static void AppendRepoRuntimeBinCandidates(
        List<string> candidates,
        string? appBase,
        string rid,
        string primaryName,
        string? alternateName)
    {
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var start in new[] { appBase, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(start))
            {
                continue;
            }

            try
            {
                for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                {
                    var runtimeBin = Path.Combine(dir.FullName, "artifacts", "runtime-bin", rid);
                    var slnx = Path.Combine(dir.FullName, "Intochat.OS.slnx");
                    if ((File.Exists(slnx) || Directory.Exists(runtimeBin)) && seenRoots.Add(dir.FullName))
                    {
                        candidates.Add(Path.Combine(runtimeBin, primaryName));
                        if (alternateName is not null)
                        {
                            candidates.Add(Path.Combine(runtimeBin, alternateName));
                        }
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
                candidates.Add(Path.Combine(clean, exeName));
                if (alternateName is not null)
                {
                    candidates.Add(Path.Combine(clean, alternateName));
                }
            }
        }
    }
}
