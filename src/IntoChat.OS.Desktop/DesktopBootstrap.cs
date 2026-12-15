using System.Buffers;
using System.Buffers.Text;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using DigitalBrain.Identity.Local.Custody;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

internal static class DesktopBootstrap
{
    public const int DefaultPort = 5080;

    public const string HomeEnvVar = "IntoChatOS__Home";
    public const string LegacyDesktopDataEnvVar = "INTOCHATOS_DESKTOP_DATA";
    public const string DesktopPortEnvVar = "INTOCHATOS_DESKTOP_PORT";
    public const string DesktopEnvironmentEnvVar = "INTOCHATOS_DESKTOP_ENVIRONMENT";
    public const string AspNetCoreEnvironmentEnvVar = "ASPNETCORE_ENVIRONMENT";
    public const string MasterKeyEnvVar = "IntoChatOS__MasterKey";
    public const string AuthorityIdentityPostureEnvVar = "IntoChatOS__Authority__Identity__Posture";
    public const string PresenceTokenEnvVar = "INTOCHAT_PRESENCE_TOKEN";
    public const string ModulesDisabledEnvVar = "INTOCHAT_OS_MODULES_DISABLED";
    public const string OrleansDashboardEnabledEnvVar = "OrleansDashboard__Enabled";
    public const string IntoChatOrleansDashboardEnabledEnvVar = "IntoChatOS__OrleansDashboard__Enabled";
    public const string ShellUiBaseEnvVar = "INTOCHATOS_UI_BASE";
    public const string SpikeWindowsEnvVar = "SPIKE_WINDOWS";

    private static readonly string[] LegacyAppDataDirectoryNames = ["IntoChatOS", "IntoChat", "intochat"];
    private static readonly string[] LegacyMigratedFiles = ["machine-id"];
    private static readonly string[] LegacyMigratedDirectories = ["state", "behaviors", "brains", "channels", "identity", "config"];
    private static readonly string[] ConfigurableDesktopModules = ["github", "time", "salesforce", "gmail"];
    private static readonly HashSet<string> LegacyExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "assets",
        "deploy-tools",
        "test-credentials",
        "run",
        "logs",
        "secrets",
    };

    public static string KernelConfigFilePath(DesktopLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Path.Combine(layout.RunDirectory, "kernel.config.json");
    }

    public static readonly string[] DefaultDisabledDesktopModules = ["salesforce", "gmail"];

    public static string ModuleEnabledEnvVar(string moduleId)
        => $"IntoChatOS__Modules__{moduleId}__Enabled";

    public static bool IsPathOnRemovableDrive(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            var drive = new DriveInfo(root);
            return drive.IsReady && drive.DriveType == DriveType.Removable;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    public static string ResolveHomeDirectory(Func<string, string?>? getEnv = null, string? userProfileOverride = null, string? baseDirectoryOverride = null)
    {
        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        if (readEnv(HomeEnvVar) is { Length: > 0 } configuredHome && !string.IsNullOrWhiteSpace(configuredHome))
        {
            var trimmed = configuredHome.Trim();
            if (string.Equals(trimmed, ":amnesic:", StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmed, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                return trimmed;
            }

            return Path.GetFullPath(trimmed);
        }

        if (readEnv(LegacyDesktopDataEnvVar) is { Length: > 0 } legacyHome && !string.IsNullOrWhiteSpace(legacyHome))
        {
            return Path.GetFullPath(legacyHome.Trim());
        }

        var baseDir = !string.IsNullOrWhiteSpace(baseDirectoryOverride) ? baseDirectoryOverride : AppContext.BaseDirectory;
        if (IsPathOnRemovableDrive(baseDir))
        {
            var trimmedBase = Path.TrimEndingDirectorySeparator(Path.GetFullPath(baseDir));
            var parent = Path.GetDirectoryName(trimmedBase);
            var portableRoot = !string.IsNullOrWhiteSpace(parent) && string.Equals(Path.GetFileName(trimmedBase), "bin", StringComparison.OrdinalIgnoreCase)
                ? parent
                : trimmedBase;
            return Path.Combine(portableRoot, "state");
        }

        var profile = !string.IsNullOrWhiteSpace(userProfileOverride)
            ? userProfileOverride
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, ".intochat");
    }

    public static DesktopLayout ResolveLayout(string homeDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDirectory);
        var isVolatile = string.Equals(homeDirectory.Trim(), ":amnesic:", StringComparison.OrdinalIgnoreCase)
            || string.Equals(homeDirectory.Trim(), ":memory:", StringComparison.OrdinalIgnoreCase);
        var root = isVolatile
            ? Path.Combine(Path.GetTempPath(), "intochat-amnesic-run")
            : Path.GetFullPath(homeDirectory);
        return new DesktopLayout(
            HomeDirectory: isVolatile ? homeDirectory.Trim() : root,
            SecretsDirectory: Path.Combine(root, "secrets"),
            MasterKeyPath: Path.Combine(root, "secrets", "master.key"),
            LegacyMasterKeyPath: Path.Combine(root, "master-key.dpapi"),
            RunDirectory: Path.Combine(root, "run"),
            PresenceFilePath: PresenceFile.Under(root),
            KernelPidFilePath: Path.Combine(root, "run", "kernel.pid"),
            StateDirectory: Path.Combine(root, "state"),
            LogsDirectory: Path.Combine(root, "logs"),
            LegacyKernelPidFilePath: Path.Combine(root, "run", "kernel.json"));
    }

    public static int ResolvePort(Func<string, string?>? getEnv = null)
    {
        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        return int.TryParse(readEnv(DesktopPortEnvVar), NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port is > 0 and <= 65535
            ? port
            : DefaultPort;
    }

    public static bool IsStatusCommand(ReadOnlySpan<string> args)
    {
        foreach (var arg in args)
        {
            if (arg is "--status" or "status")
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsTextFormatRequested(ReadOnlySpan<string> args)
    {
        foreach (var arg in args)
        {
            if (arg is "--text" or "--format=text")
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsQuitCommand(ReadOnlySpan<string> args)
    {
        foreach (var arg in args)
        {
            if (arg is "--quit" or "--stop" or "stop")
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsUpdateCommand(ReadOnlySpan<string> args)
    {
        foreach (var arg in args)
        {
            if (arg is "--update" or "update")
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsBackgroundDaemon(ReadOnlySpan<string> args)
    {
        foreach (var arg in args)
        {
            if (arg is "--background" or "--daemon")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Determines whether closing the desktop UI shell window should leave <c>IntoChat.OS.Kernel</c> running in the
    /// background (for <c>[Every("1m")]</c> scheduled micro-apps and pending PR approvals) until <c>--quit</c> is invoked.
    /// </summary>
    public static bool ShouldKeepKernelAliveOnWindowClose(ReadOnlySpan<string> args, Func<string, string?>? getEnv = null)
    {
        var explicitHideOnClose = false;
        var explicitNoTray = false;

        foreach (var arg in args)
        {
            if (arg is "--no-tray")
            {
                explicitNoTray = true;
            }
            else if (arg is "--background" or "--daemon" or "--hide-on-close")
            {
                explicitHideOnClose = true;
            }
        }

        if (explicitNoTray)
        {
            return false;
        }

        if (explicitHideOnClose)
        {
            return true;
        }

        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        if (string.Equals(readEnv(SpikeWindowsEnvVar), "0", StringComparison.Ordinal))
        {
            return false;
        }

        foreach (var arg in args)
        {
            if (arg is "--headless")
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsHeadless(ReadOnlySpan<string> args, Func<string, string?>? getEnv = null)
    {
        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        if (string.Equals(readEnv(SpikeWindowsEnvVar), "0", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var arg in args)
        {
            if (arg is "--headless" or "--no-tray" or "--verify-boot" or "--kernel-only"
                or "--status" or "status" or "--quit" or "--stop" or "stop"
                or "--update" or "update"
                or "--background" or "--daemon")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Fast in-memory OS socket table check (&lt;0.5ms on Windows) replacing the 2,043ms closed-port HTTP SYN timeout.
    /// </summary>
    public static bool IsPortListening(int port)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(port, 0);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, 65535);
        return IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Any(ep => ep.Port == port);
    }

    public static async ValueTask<bool> WaitForUnixSocketAsync(string socketPath, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(timeout, TimeSpan.Zero);

        var fullPath = Path.GetFullPath(socketPath.Trim());
        var watch = Stopwatch.StartNew();
        var nextDelayMs = 2;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(fullPath) && IsUnixSocketListening(fullPath))
            {
                return true;
            }

            var remaining = timeout - watch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var sleep = TimeSpan.FromMilliseconds(Math.Min(nextDelayMs, remaining.TotalMilliseconds));
            if (sleep > TimeSpan.Zero)
            {
                await Task.Delay(sleep, cancellationToken).ConfigureAwait(false);
            }

            nextDelayMs = Math.Min(nextDelayMs * 2, 25);
        }
    }

    private static bool IsUnixSocketListening(string fullPath)
    {
        try
        {
            using var socket = new System.Net.Sockets.Socket(
                System.Net.Sockets.AddressFamily.Unix,
                System.Net.Sockets.SocketType.Stream,
                System.Net.Sockets.ProtocolType.Unspecified);
            socket.Connect(new System.Net.Sockets.UnixDomainSocketEndPoint(fullPath));
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    public static int[] GetBoundTcpPorts()
        => IPGlobalProperties.GetIPGlobalProperties()
            .GetActiveTcpListeners()
            .Select(static ep => ep.Port)
            .Distinct()
            .ToArray();

    public static bool IsProcessAlive(int pid)
    {
        if (pid <= 0)
        {
            return false;
        }

        try
        {
            using var proc = Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception)
        {
            Trace.TraceWarning("PID check for {0} failed: {1}", pid, ex.Message);
            return false;
        }
    }

    /// <summary>
    /// Detects legacy desktop homes under <c>%LOCALAPPDATA%\IntoChat*</c> and copies master keys and state
    /// into <paramref name="layout"/> before a new master key is minted, without overwriting existing files
    /// and without copying install artifacts such as <c>deploy-tools</c> or <c>assets</c>.
    /// </summary>
    public static bool MigrateLegacyHome(DesktopLayout layout, string? localAppDataPath = null)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (File.Exists(layout.MasterKeyPath))
        {
            return false;
        }

        var appDataRoot = !string.IsNullOrWhiteSpace(localAppDataPath)
            ? localAppDataPath
            : Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(appDataRoot) || !Directory.Exists(appDataRoot))
        {
            return false;
        }

        var sourceDir = FindBestLegacyHomeDirectory(appDataRoot, layout.HomeDirectory);
        if (sourceDir is null)
        {
            return false;
        }

        var migratedAny = false;
        Directory.CreateDirectory(layout.HomeDirectory);
        RestrictDirectoryToCurrentUser(layout.HomeDirectory);
        Directory.CreateDirectory(layout.SecretsDirectory);
        RestrictDirectoryToCurrentUser(layout.SecretsDirectory);

        foreach (var candidateKey in (string[])
        [
            Path.Combine(sourceDir, "secrets", "master.key"),
            Path.Combine(sourceDir, "master.key"),
            Path.Combine(sourceDir, "master-key.dpapi"),
        ])
        {
            if (File.Exists(candidateKey))
            {
                // Key files arrive whole or not at all, and never over a file another start already moved in.
                if (string.Equals(Path.GetFileName(candidateKey), "master-key.dpapi", StringComparison.OrdinalIgnoreCase)
                    && MachineKeyFile.CopyNew(candidateKey, layout.LegacyMasterKeyPath))
                {
                    RestrictFileToCurrentUser(layout.LegacyMasterKeyPath);
                }

                if (MachineKeyFile.CopyNew(candidateKey, layout.MasterKeyPath))
                {
                    RestrictFileToCurrentUser(layout.MasterKeyPath);
                }

                migratedAny = true;
                break;
            }
        }

        foreach (var fileName in LegacyMigratedFiles)
        {
            var srcFile = Path.Combine(sourceDir, fileName);
            var dstFile = Path.Combine(layout.HomeDirectory, fileName);
            if (File.Exists(srcFile) && !File.Exists(dstFile))
            {
                File.Copy(srcFile, dstFile, overwrite: false);
                migratedAny = true;
            }
        }

        foreach (var dirName in LegacyMigratedDirectories)
        {
            if (LegacyExcludedDirectories.Contains(dirName))
            {
                continue;
            }

            var srcSubDir = Path.Combine(sourceDir, dirName);
            if (!Directory.Exists(srcSubDir))
            {
                continue;
            }

            var dstSubDir = Path.Combine(layout.HomeDirectory, dirName);
            if (CopyDirectoryWithoutOverwrite(srcSubDir, dstSubDir))
            {
                migratedAny = true;
            }
        }

        return migratedAny;
    }

    private static string? FindBestLegacyHomeDirectory(string appDataRoot, string targetHomeDirectory)
    {
        var fullTarget = Path.GetFullPath(targetHomeDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var orderedCandidates = new List<string>();

        foreach (var preferred in LegacyAppDataDirectoryNames)
        {
            var candidate = Path.Combine(appDataRoot, preferred);
            if (seen.Add(candidate))
            {
                orderedCandidates.Add(candidate);
            }
        }

        foreach (var wildcard in Directory.GetDirectories(appDataRoot, "IntoChat*", SearchOption.TopDirectoryOnly))
        {
            if (seen.Add(wildcard))
            {
                orderedCandidates.Add(wildcard);
            }
        }

        string? fallbackWithState = null;
        foreach (var candidate in orderedCandidates)
        {
            var fullCandidate = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullCandidate, fullTarget, StringComparison.OrdinalIgnoreCase) || !Directory.Exists(fullCandidate))
            {
                continue;
            }

            if (File.Exists(Path.Combine(fullCandidate, "secrets", "master.key"))
                || File.Exists(Path.Combine(fullCandidate, "master.key"))
                || File.Exists(Path.Combine(fullCandidate, "master-key.dpapi")))
            {
                return fullCandidate;
            }

            if (fallbackWithState is null && LegacyMigratedDirectories.Any(d => Directory.Exists(Path.Combine(fullCandidate, d)) && Directory.EnumerateFileSystemEntries(Path.Combine(fullCandidate, d)).Any()))
            {
                fallbackWithState = fullCandidate;
            }
        }

        return fallbackWithState;
    }

    private static bool CopyDirectoryWithoutOverwrite(string sourceDir, string targetDir)
    {
        var copiedAny = false;
        Directory.CreateDirectory(targetDir);
        foreach (var filePath in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(targetDir, Path.GetFileName(filePath));
            if (!File.Exists(destFile))
            {
                File.Copy(filePath, destFile, overwrite: false);
                copiedAny = true;
            }
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            var name = Path.GetFileName(subDir);
            if (LegacyExcludedDirectories.Contains(name))
            {
                continue;
            }

            if (CopyDirectoryWithoutOverwrite(subDir, Path.Combine(targetDir, name)))
            {
                copiedAny = true;
            }
        }

        return copiedAny;
    }

    public static string GeneratePresenceToken()
    {
        Span<byte> random = stackalloc byte[32];
        RandomNumberGenerator.Fill(random);
        return Convert.ToBase64String(random)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static string? ReadPresenceToken(string presenceFilePath)
    {
        try
        {
            return PresenceFile.ReadToken(presenceFilePath) is { Length: >= 32 } token ? token : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Failed to read presence file '{0}': {1}", presenceFilePath, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Writes a fresh 256-bit presence token to <paramref name="presenceFilePath"/> with Owner-only ACLs,
    /// or reuses an existing valid token when attaching to an already-running kernel (`createNew: false`).
    /// </summary>
    public static string EnsurePresenceToken(string presenceFilePath, bool createNew = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(presenceFilePath);
        var fullPath = Path.GetFullPath(presenceFilePath);
        var runDir = Path.GetDirectoryName(fullPath)
            ?? throw new InvalidOperationException($"Presence path '{fullPath}' has no parent directory.");

        Directory.CreateDirectory(runDir);
        RestrictDirectoryToCurrentUser(runDir);

        if (!createNew && ReadPresenceToken(fullPath) is { } existing)
        {
            return existing;
        }

        var token = GeneratePresenceToken();
        var tempPath = fullPath + ".tmp." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        File.WriteAllText(tempPath, token, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        RestrictFileToCurrentUser(tempPath);
        File.Move(tempPath, fullPath, overwrite: true);
        RestrictFileToCurrentUser(fullPath);
        return token;
    }

    public static void RestrictDirectoryToCurrentUser(string directoryPath)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var ownerSid = identity.User;
                if (ownerSid is null)
                {
                    return;
                }

                var directoryInfo = new DirectoryInfo(directoryPath);
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    ownerSid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                directoryInfo.SetAccessControl(security);
            }
            catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                // Removable exFAT / FAT32 USB drives do not support NTFS ACLs.
            }
        }
        else
        {
            File.SetUnixFileMode(directoryPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    public static void RestrictFileToCurrentUser(string filePath)
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var ownerSid = identity.User;
                if (ownerSid is null)
                {
                    return;
                }

                var fileInfo = new FileInfo(filePath);
                var security = new FileSecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(
                    ownerSid,
                    FileSystemRights.FullControl,
                    InheritanceFlags.None,
                    PropagationFlags.None,
                    AccessControlType.Allow));
                fileInfo.SetAccessControl(security);
            }
            catch (Exception ex) when (ex is InvalidOperationException or PlatformNotSupportedException or UnauthorizedAccessException)
            {
                // Removable exFAT / FAT32 USB drives do not support NTFS ACLs.
            }
        }
        else
        {
            File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    public static ProcessStartInfo BuildKernelStartInfo(
        string osDirectory,
        Uri kernelUrl,
        DesktopLayout layout,
        string masterKey,
        string presenceToken,
        Func<string, string?>? getEnv = null,
        bool redirectOutput = true,
        string? portablePassphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(osDirectory);
        ArgumentNullException.ThrowIfNull(kernelUrl);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(masterKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(presenceToken);

        var readEnv = getEnv ?? Environment.GetEnvironmentVariable;
        var exeName = OperatingSystem.IsWindows() ? "IntoChat.OS.Kernel.exe" : "IntoChat.OS.Kernel";
        var exePath = Path.Combine(osDirectory, exeName);
        if (!File.Exists(exePath))
        {
            var flatCandidate = Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(osDirectory)) ?? osDirectory, exeName);
            if (File.Exists(flatCandidate))
            {
                osDirectory = Path.GetDirectoryName(flatCandidate)!;
                exePath = flatCandidate;
            }
        }

        var start = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = osDirectory,
            RedirectStandardOutput = redirectOutput,
            RedirectStandardError = redirectOutput,
        };

        var environment = start.Environment;
        ChildEnvironmentPolicy.Scrub(environment);
        var envAllowLan = readEnv("INTOCHATOS_ALLOW_LAN");
        var allowLan = envAllowLan is { Length: > 0 }
            ? string.Equals(envAllowLan, "true", StringComparison.OrdinalIgnoreCase)
            : IntoChat.OS.Boot.Contracts.DesktopNetworkSettings.ReadOrDefault(layout.RunDirectory).AllowLanMobile;
        var manifestPath = Path.Combine(layout.RunDirectory, "kernel.manifest.json");
        Directory.CreateDirectory(layout.RunDirectory);
        RestrictDirectoryToCurrentUser(layout.RunDirectory);
        var effectivePortablePassphrase = portablePassphrase ?? readEnv(DesktopMasterKey.PortablePassphraseEnvVar);
        var manifest = new IntoChat.OS.Boot.Contracts.KernelBootManifest(
            HomeDirectory: layout.HomeDirectory,
            MasterKey: masterKey,
            PresenceTokenFile: layout.PresenceFilePath,
            PresenceTokenHash: PresenceProof.ComputeTokenHash(presenceToken),
            Port: kernelUrl.Port,
            AllowLanMobile: allowLan,
            PortablePassphrase: string.IsNullOrWhiteSpace(effectivePortablePassphrase) ? null : effectivePortablePassphrase);
        IntoChat.OS.Boot.Contracts.KernelBootManifest.Write(manifestPath, manifest);
        RestrictFileToCurrentUser(manifestPath);
        start.ArgumentList.Add($"--manifest={manifestPath}");

        environment[AspNetCoreEnvironmentEnvVar] = readEnv(DesktopEnvironmentEnvVar) is { Length: > 0 } named
            ? named
            : "Production";
        environment[AuthorityIdentityPostureEnvVar] = manifest.AuthPosture;
        var dashboardEnabled = readEnv(IntoChatOrleansDashboardEnabledEnvVar)
            ?? readEnv(OrleansDashboardEnabledEnvVar)
            ?? "true";
        environment[OrleansDashboardEnabledEnvVar] = dashboardEnabled;
        environment[IntoChatOrleansDashboardEnabledEnvVar] = dashboardEnabled;

        var disabledCsv = readEnv(ModulesDisabledEnvVar) is { Length: > 0 } configuredDisabled
            ? configuredDisabled
            : string.Join(',', DefaultDisabledDesktopModules);
        environment[ModulesDisabledEnvVar] = disabledCsv;

        // Clear any ambient inherited disablement on github or time unless explicitly listed in disabledCsv.
        var disabledModules = disabledCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in ConfigurableDesktopModules)
        {
            var key = ModuleEnabledEnvVar(candidate);
            if (disabledModules.Contains(candidate))
            {
                environment[key] = "false";
            }
            else
            {
                environment.Remove(key);
            }
        }

        return start;
    }

    public static ProcessStartInfo BuildShellStartInfo(
        string shellDirectory,
        Uri kernelUrl,
        string presenceToken,
        bool createNoWindow = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shellDirectory);
        ArgumentNullException.ThrowIfNull(kernelUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(presenceToken);

        var exePath = OperatingSystem.IsWindows()
            ? Path.Combine(shellDirectory, "intochat_os_flutter.exe")
            : OperatingSystem.IsMacOS() && File.Exists(Path.Combine(shellDirectory, "intochat_os_flutter.app", "Contents", "MacOS", "intochat_os_flutter"))
                ? Path.Combine(shellDirectory, "intochat_os_flutter.app", "Contents", "MacOS", "intochat_os_flutter")
                : Path.Combine(shellDirectory, "intochat_os_flutter");
        var start = new ProcessStartInfo(exePath)
        {
            UseShellExecute = false,
            CreateNoWindow = createNoWindow,
            WorkingDirectory = shellDirectory,
        };
        ChildEnvironmentPolicy.Scrub(start.Environment);
        start.Environment[ShellUiBaseEnvVar] = kernelUrl.ToString();
        start.ArgumentList.Add($"--presence-token={presenceToken}");
        return start;
    }

    public const string EnrollProtocolScheme = DesktopEnrollment.EnrollProtocolScheme;
    public const string EnrollProtocolHost = DesktopEnrollment.EnrollProtocolHost;

    public static bool TryExtractEnrollUri(ReadOnlySpan<string> args, out string? enrollUri)
        => DesktopEnrollment.TryExtractEnrollUri(args, out enrollUri);

    public static bool TryParseEnrollUri(string? rawUri, out Uri? server, out string? code, out string? error)
        => DesktopEnrollment.TryParseEnrollUri(rawUri, out server, out code, out error);

    public static string GetSingleInstancePipeName(DesktopLayout layout)
        => DesktopEnrollment.GetSingleInstancePipeName(layout);

    public static Task<bool> TryForwardEnrollUriAsync(string pipeName, string enrollUri, TimeSpan timeout, CancellationToken cancellationToken = default)
        => DesktopEnrollment.TryForwardEnrollUriAsync(pipeName, enrollUri, timeout, cancellationToken);

    public static IDisposable StartEnrollPipeServer(string pipeName, Func<string, CancellationToken, Task<bool>> onEnrollUri, CancellationToken cancellationToken)
        => DesktopEnrollment.StartEnrollPipeServer(pipeName, onEnrollUri, cancellationToken);

    public static Task<(bool Succeeded, string? Error)> SendEnrollToKernelAsync(HttpClient http, Uri kernelUrl, string presenceToken, string enrollUri, CancellationToken cancellationToken = default)
        => DesktopEnrollment.SendEnrollToKernelAsync(http, kernelUrl, presenceToken, enrollUri, cancellationToken);

    public static void WriteKernelPidRecord(string pidFilePath, int pid, int port, int? unitHostPid = null, bool background = false)
        => DesktopKernelStatus.WriteKernelPidRecord(pidFilePath, pid, port, unitHostPid, background);

    public static bool TryReadKernelPidRecord(string pidFilePath, out int pid, out int port)
        => DesktopKernelStatus.TryReadKernelPidRecord(pidFilePath, out pid, out port);

    public static bool TryReadKernelPidRecord(string pidFilePath, out KernelPidRecord record)
        => DesktopKernelStatus.TryReadKernelPidRecord(pidFilePath, out record);

    public static bool TryReadLayoutPidRecord(DesktopLayout layout, out KernelPidRecord record)
        => DesktopKernelStatus.TryReadLayoutPidRecord(layout, out record);

    public static DesktopStatusSnapshot ProbeStatus(DesktopLayout layout, int configuredPort, Func<int, bool>? isPortListening = null, Func<int, bool>? isProcessAlive = null)
        => DesktopKernelStatus.ProbeStatus(layout, configuredPort, isPortListening, isProcessAlive);

    public static string FormatStatus(DesktopStatusSnapshot snapshot, bool textFormat = false)
        => DesktopKernelStatus.FormatStatus(snapshot, textFormat);

    public static Task<DesktopStopResult> StopRunningKernelAsync(
        DesktopLayout layout,
        int configuredPort,
        HttpMessageHandler? httpHandler = null,
        Action<int>? killProcessTree = null,
        Func<int, bool>? isProcessAlive = null,
        Func<int, bool>? isPortListening = null,
        CancellationToken cancellationToken = default)
        => DesktopKernelStatus.StopRunningKernelAsync(layout, configuredPort, httpHandler, killProcessTree, isProcessAlive, isPortListening, cancellationToken);

    public static void KillProcessTreeById(int pid)
        => DesktopKernelStatus.KillProcessTreeById(pid);

    public static bool TryDeleteRunFile(string path)
        => DesktopKernelStatus.TryDeleteRunFile(path);
}
