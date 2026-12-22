using System.Runtime.CompilerServices;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.State;
using IntoChat.OS.Host.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Strategies;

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

    private static readonly ConditionalWeakTable<SovereignHome, string> InMemoryScopes = new();

    private string InMemoryScope => InMemoryScopes.GetValue(this, static _ => Guid.NewGuid().ToString("N")[..12]);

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

    public string SystemSqliteConnectionString => IsInMemory
        ? $"Data Source=intochat-system-amnesic-{InMemoryScope};Mode=Memory;Cache=Shared"
        : $"Data Source={SystemVaultDbPath};Mode=ReadWriteCreate;Pooling=False";

    public string BrainSqliteConnectionString(string brainId) => IsInMemory
        ? $"Data Source=intochat-brain-{InMemoryScope}-{brainId};Mode=Memory;Cache=Shared"
        : $"Data Source={BrainVaultDbPath(brainId)};Mode=ReadWriteCreate;Pooling=False";

    public static bool IsAmnesicToken(string? rawHome)
        => string.Equals(rawHome?.Trim(), AmnesicToken, StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawHome?.Trim(), MemoryToken, StringComparison.OrdinalIgnoreCase);

    public static SovereignHome Resolve(IConfiguration configuration, Func<string, bool>? isRemovableDriveProbe = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var rawHome = configuration[IntoChatOSNames.HomeKey]?.Trim();
        var rawBootMode = configuration[IntoChatOSNames.BootModeKey]?.Trim();
        var topology = configuration[IntoChatOSNames.TopologyKey]?.Trim();

        if (IsAmnesicRequest(rawHome, rawBootMode))
        {
            return ResolveAmnesic();
        }

        if (string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase))
        {
            return ResolveCloud(rawHome);
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(rawHome) ? ExpandHomePath(rawHome) : DefaultInstalledHomePath();
        var removableCheck = isRemovableDriveProbe ?? IsPathOnRemovableDrive;
        var isPortableUsb = string.Equals(rawBootMode, "portable", StringComparison.OrdinalIgnoreCase) || removableCheck(resolvedPath);
        return new SovereignHome(
            isPortableUsb ? SovereignPersistenceMode.PortableStateful : SovereignPersistenceMode.InstalledMainOs,
            resolvedPath,
            IsInMemory: false,
            isPortableUsb ? MasterKeyCustodyKind.PortableFido2 : MasterKeyCustodyKind.Tpm);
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
            : Path.Combine(Path.GetTempPath(), "intochat-amnesic-ram");
        return new SovereignHome(SovereignPersistenceMode.PortableAmnesic, ramRoot, IsInMemory: true, MasterKeyCustodyKind.EphemeralRam);
    }

    private static SovereignHome ResolveCloud(string? rawHome)
    {
        var cloudScratch = !string.IsNullOrWhiteSpace(rawHome)
            ? Path.GetFullPath(rawHome)
            : Path.Combine(Path.GetTempPath(), "intochat-cloud-cache");
        return new SovereignHome(SovereignPersistenceMode.Cloud, cloudScratch, IsInMemory: false, MasterKeyCustodyKind.Configured);
    }

    private static string ExpandHomePath(string raw)
    {
        if (raw == "~" || raw.StartsWith("~/", StringComparison.Ordinal) || raw.StartsWith("~\\", StringComparison.Ordinal))
        {
            var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            raw = Path.Combine(user, raw.Length > 2 ? raw[2..] : string.Empty);
        }

        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw));
    }

    private static string DefaultInstalledHomePath()
    {
        if (System.IO.Directory.Exists("/var/lib/intochat"))
        {
            return "/var/lib/intochat";
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, ".intochat");
    }
}

public interface IBootstrapStrategy : IAsyncDisposable
{
    string Name { get; }

    void ConfigureBuilder(WebApplicationBuilder builder);

    void OnApplicationBuilt(WebApplication app);

    void MarkIntentionalShutdown();
}

public interface IIsolationStrategy
{
    string Name { get; }

    bool SupportsLocalOciContainers { get; }

    bool OffloadsOciToMesh { get; }

    void Register(IServiceCollection services, IConfiguration configuration);
}

public interface ILedgerAnchorStrategy
{
    string LedgerId { get; }

    ValueTask<string> AnchorMerkleRootAsync(
        string brainId,
        string commitCid,
        ReadOnlyMemory<byte> merkleRoot32,
        ReadOnlyMemory<byte> ownerP256Signature,
        CancellationToken ct = default);
}

public sealed record EnvironmentProfile(
    string Name,
    SovereignHome Home,
    IBootstrapStrategy Bootstrap,
    IBrainStorageSuite? Storage = null,
    IIsolationStrategy? Isolation = null,
    ILedgerAnchorStrategy? LedgerAnchor = null);

public sealed class StandardHostBootstrapStrategy(Action<WebApplicationBuilder>? configureManifest = null) : IBootstrapStrategy
{
    public string Name => "host-daemon";

    public void ConfigureBuilder(WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        configureManifest?.Invoke(builder);
    }

    public void OnApplicationBuilt(WebApplication app)
    {
    }

    public void MarkIntentionalShutdown()
    {
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
