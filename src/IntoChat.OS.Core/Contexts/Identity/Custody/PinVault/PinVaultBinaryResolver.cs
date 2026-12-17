using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Host.Custody.PinVault;

/// <summary>
/// Resolves <c>pin-vault</c> and <c>pin-vault-gui</c> binaries across Windows, macOS, and Linux.
/// Checks explicit configuration/environment overrides first, then platform-standard installation paths and <c>PATH</c>.
/// </summary>
public static class PinVaultBinaryResolver
{
    public const string PinVaultBinaryConfigKey = "IntoChatOS:Secrets:PinVault:BinaryPath";
    public const string PinVaultGuiBinaryConfigKey = "IntoChatOS:Secrets:PinVault:GuiBinaryPath";
    public const string PinVaultHomeConfigKey = "IntoChatOS:Secrets:PinVault:Home";
    public const string PinVaultBinaryEnvVar = "PIN_VAULT_BIN";
    public const string PinVaultGuiBinaryEnvVar = "PIN_VAULT_GUI_BIN";
    public const string PinVaultHomeEnvVar = "PIN_VAULT_HOME";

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
        var exeName = isWindows && !baseName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? $"{baseName}.exe"
            : baseName;

        var candidates = new List<string>();
        var appBase = string.IsNullOrWhiteSpace(appBaseDirectory) ? AppContext.BaseDirectory : appBaseDirectory;

        if (isWindows)
        {
            var effectiveLocalAppData = localAppData ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(effectiveLocalAppData))
            {
                candidates.Add(Path.Combine(effectiveLocalAppData, "pin-vault", "bin", exeName));
            }

            if (!string.IsNullOrWhiteSpace(appBase))
            {
                candidates.Add(Path.Combine(appBase, "runtime", "bin", exeName));
            }

            AppendPathEntries(candidates, pathEnvironment ?? Environment.GetEnvironmentVariable("PATH"), exeName, ';');
            return candidates;
        }

        if (isMacOs)
        {
            candidates.Add($"/Applications/PinVault.app/Contents/MacOS/{baseName}");
            candidates.Add($"/opt/homebrew/bin/{baseName}");
            candidates.Add($"/usr/local/bin/{baseName}");
            if (!string.IsNullOrWhiteSpace(appBase))
            {
                candidates.Add(Path.Combine(appBase, "runtime", "bin", baseName));
            }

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

    private static void AppendPathEntries(List<string> candidates, string? pathEnv, string exeName, char separator)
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
            }
        }
    }
}
