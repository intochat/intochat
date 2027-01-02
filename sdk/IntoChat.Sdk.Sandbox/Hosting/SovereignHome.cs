using System.Runtime.CompilerServices;
using IntoChat.Host.Configuration;
using IntoChat.Sdk.Secrets;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Sdk.Sandbox.Hosting;

public enum SovereignPersistenceMode
{
    PortableStateful = 0,
    PortableAmnesic = 1,
    InstalledMainOs = 2,
    Cloud = 3,
}

public enum WorkloadIsolationTier
{
    CoreNative = 0,
    MicroSandbox = 1,
    OciContainer = 2,
}

public sealed record SovereignHome(
    SovereignPersistenceMode Mode,
    string RootPath,
    bool IsInMemory,
    MasterKeyCustodyKind DefaultCustodyKind)
{
    public const string AmnesicToken = ":amnesic:";
    public const string MemoryToken = ":memory:";

    // What a launcher or a person may set; the home key comes first. Private, so that nobody else reads it.
    private const string LauncherVariable = "INTOCHAT_HOME";
    private const string DefaultFolderName = ".intochat";

    /// <summary>The home as it was asked for, unchanged; null when nobody asked and the default applies.</summary>
    public string? Requested { get; init; }

    /// <summary>
    /// What a child process gets as its <see cref="IntoChatOSNames.HomeKey"/>: the token of an amnesic home,
    /// else the full path, because a child has another working folder and the shell does not expand "~".
    /// </summary>
    public string ForChildProcess => !IsInMemory ? RootPath : IsAmnesicToken(Requested) ? Requested! : AmnesicToken;

    public string SystemVaultDbPath => Path.Combine(RootPath, "system.vault.db");

    public static long DefaultHostGpuDesktopReserveBytes
        => OperatingSystem.IsWindows() ? 4_608L * 1024L * 1024L : 2_048L * 1024L * 1024L;

    public string PortableCustodyHeaderPath => Path.Combine(RootPath, "custody.icp2");

    public string BrainDirectory(string brainId) => Path.Combine(RootPath, "brains", brainId);

    public string BrainVaultDbPath(string brainId) => Path.Combine(BrainDirectory(brainId), "brain.vault.db");

    public string BrainRelatePath(string brainId) => Path.Combine(BrainDirectory(brainId), "relate.rl");

    public string BrainVectorSlabPath(string brainId) => Path.Combine(BrainDirectory(brainId), "vectors.slab");

    public string BrainVectorWalPath(string brainId) => Path.Combine(BrainDirectory(brainId), "vectors.wal");

    public string BrainGraphBCsrPath(string brainId) => Path.Combine(BrainDirectory(brainId), "graphb.csr");

    public string BrainCasDirectory(string brainId) => Path.Combine(BrainDirectory(brainId), "cas");

    public string PostgresDataDir => Path.Combine(RootPath, "postgres", "data");

    public string PostgresSocketDir => Path.Combine(RootPath, "run");

    public static bool IsAmnesicToken(string? rawHome)
        => string.Equals(rawHome?.Trim(), AmnesicToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawHome?.Trim(), MemoryToken, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The one place that turns settings into a home folder: the home key, else the launcher variable, else
    /// the default folder in the user profile. Everything else takes the registered <see cref="SovereignHome"/>.
    /// Two machines must not share a home over a network file system; nothing here detects that.
    /// </summary>
    public static SovereignHome Resolve(
        IConfiguration configuration,
        Func<string, bool>? isRemovableDriveProbe = null,
        Func<string, string?>? environment = null,
        string? userProfile = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Resolve(key => configuration[key], isRemovableDriveProbe, environment, userProfile);
    }

    /// <summary>The home as a process without the kernel's configuration sees it: its environment only.</summary>
    public static SovereignHome ResolveForProcess(string? explicitHome = null)
        => Resolve(key => key == IntoChatOSNames.HomeKey && !string.IsNullOrWhiteSpace(explicitHome)
            ? explicitHome
            : Environment.GetEnvironmentVariable(key.Replace(":", "__", StringComparison.Ordinal)));

    /// <summary>The default home of this user, whichever home is in use.</summary>
    public static string DefaultPath(string? userProfile = null)
        => Path.Combine(userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), DefaultFolderName);

    public static SovereignHome Resolve(
        Func<string, string?> setting,
        Func<string, bool>? isRemovableDriveProbe = null,
        Func<string, string?>? environment = null,
        string? userProfile = null)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var rawHome = Trimmed(setting(IntoChatOSNames.HomeKey))
            ?? Trimmed((environment ?? Environment.GetEnvironmentVariable)(LauncherVariable));
        var profile = userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return ResolveRequested(rawHome, setting, isRemovableDriveProbe, profile) with { Requested = rawHome };
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static SovereignHome ResolveRequested(
        string? rawHome,
        Func<string, string?> setting,
        Func<string, bool>? isRemovableDriveProbe,
        string userProfile)
    {
        var rawBootMode = setting(IntoChatOSNames.BootModeKey)?.Trim();
        var topology = setting(IntoChatOSNames.TopologyKey)?.Trim();

        if (IsAmnesicRequest(rawHome, rawBootMode))
        {
            return ResolveAmnesic();
        }

        if (string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase))
        {
            return ResolveCloud(rawHome);
        }

        var resolvedPath = rawHome is not null ? ExpandHomePath(rawHome, userProfile) : DefaultPath(userProfile);
        var removableCheck = isRemovableDriveProbe ?? IsPathOnRemovableDrive;
        var isPortableUsb = string.Equals(rawBootMode, "portable", StringComparison.OrdinalIgnoreCase) || removableCheck(resolvedPath);
        return new SovereignHome(
            isPortableUsb ? SovereignPersistenceMode.PortableStateful : SovereignPersistenceMode.InstalledMainOs,
            resolvedPath,
            IsInMemory: false,
            isPortableUsb ? MasterKeyCustodyKind.File : MasterKeyCustodyKind.Tpm);
    }

    public static bool IsPathOnRemovableDrive(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return false;
        }

        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(fullPath));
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

    private static bool IsAmnesicRequest(string? rawHome, string? rawBootMode)
        => IsAmnesicToken(rawHome)
            || string.Equals(rawBootMode, "ephemeral", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawBootMode, "amnesic", StringComparison.OrdinalIgnoreCase);

    private static SovereignHome ResolveAmnesic()
    {
        var ramRoot = System.IO.Directory.Exists("/run/intochat")
            ? "/run/intochat/amnesic"
            : Path.Combine(Path.GetTempPath(), $"intochat-amnesic-ram-{Environment.UserName}");
        ClaimSharedTemporaryFolder(ramRoot);
        return new SovereignHome(SovereignPersistenceMode.PortableAmnesic, ramRoot, IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);
    }

    // On Linux every user shares the temporary folder, and programs are started from the home. So the folder must
    // belong to this user: only its owner may change its mode.
    private static void ClaimSharedTemporaryFolder(string path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        try
        {
            System.IO.Directory.CreateDirectory(path, ownerOnly);
            File.SetUnixFileMode(path, ownerOnly);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new InvalidOperationException($"The temporary home {path} belongs to another user. Remove it, or set {IntoChatOSNames.HomeKey} to a folder of your own.", ex);
        }
    }

    private static SovereignHome ResolveCloud(string? rawHome)
    {
        var cloudScratch = rawHome is not null
            ? Path.GetFullPath(rawHome)
            : Path.Combine(Path.GetTempPath(), "intochat-cloud-cache");
        return new SovereignHome(SovereignPersistenceMode.Cloud, cloudScratch, IsInMemory: false, MasterKeyCustodyKind.Configured);
    }

    private static string ExpandHomePath(string raw, string userProfile)
    {
        if (raw == "~" || raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal))
        {
            raw = Path.Combine(userProfile, raw.Length > 2 ? raw[2..] : string.Empty);
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
    }
}
