using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.State;
using IntoChat.OS.Host.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.Strategies;

/// <summary>Physical persistence & sovereignty posture of the current host environment.</summary>
public enum SovereignPersistenceMode
{
    PortableStateful = 0,
    PortableAmnesic = 1,
    InstalledMainOs = 2,
    Cloud = 3,
}

/// <summary>Workload isolation tier matching IntoChat's 3-tier execution model.</summary>
public enum WorkloadIsolationTier
{
    CoreNative = 0,
    MicroSandbox = 1,
    OciContainer = 2,
}

/// <summary>Voice & realtime call transport tier across offline, Mesh P2P, and multi-party SFU rooms.</summary>
public enum CallTransportTier
{
    DirectLocalTalk = 0,
    MeshDirectWebRtc = 1,
    MeshOrCloudSfu = 2,
}

/// <summary>
/// Single-root canonical resolution of <c>&lt;Home&gt;</c> across Portable Stateful USB (<c>F:\IntoChat\state</c>),
/// Portable Amnesic RAM (<c>:amnesic:</c> / <c>:memory:</c>), Installed Main OS, and Cloud.
/// </summary>
public sealed record SovereignHome(
    SovereignPersistenceMode Mode,
    string RootPath,
    bool IsInMemory,
    MasterKeyCustodyKind DefaultCustodyKind)
{
    public const string AmnesicToken = ":amnesic:";
    public const string MemoryToken = ":memory:";

    public string SystemVaultDbPath => Path.Combine(RootPath, "system.vault.db");

    /// <summary>Default desktop WDDM / display / local voice VRAM headroom bytes on the current host platform.</summary>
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
        ? "Data Source=intochat-system-amnesic;Mode=Memory;Cache=Shared"
        : $"Data Source={SystemVaultDbPath};Mode=ReadWriteCreate;Pooling=False";

    public string BrainSqliteConnectionString(string brainId) => IsInMemory
        ? $"Data Source=intochat-brain-{brainId};Mode=Memory;Cache=Shared"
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

        if (IsAmnesicToken(rawHome)
            || string.Equals(rawBootMode, "ephemeral", StringComparison.OrdinalIgnoreCase)
            || string.Equals(rawBootMode, "amnesic", StringComparison.OrdinalIgnoreCase))
        {
            var ramRoot = Directory.Exists("/run/intochat")
                ? "/run/intochat/amnesic"
                : Path.Combine(Path.GetTempPath(), "intochat-amnesic-ram");
            return new SovereignHome(
                SovereignPersistenceMode.PortableAmnesic,
                ramRoot,
                IsInMemory: true,
                MasterKeyCustodyKind.EphemeralRam);
        }

        if (string.Equals(topology, IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase))
        {
            var cloudScratch = !string.IsNullOrWhiteSpace(rawHome)
                ? Path.GetFullPath(rawHome)
                : Path.Combine(Path.GetTempPath(), "intochat-cloud-cache");
            return new SovereignHome(
                SovereignPersistenceMode.Cloud,
                cloudScratch,
                IsInMemory: false,
                MasterKeyCustodyKind.Configured);
        }

        var resolvedPath = !string.IsNullOrWhiteSpace(rawHome)
            ? ExpandHomePath(rawHome)
            : DefaultInstalledHomePath();

        var removableCheck = isRemovableDriveProbe ?? IsPathOnRemovableDrive;
        var isPortableUsb = string.Equals(rawBootMode, "portable", StringComparison.OrdinalIgnoreCase)
            || removableCheck(resolvedPath);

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
        if (Directory.Exists("/var/lib/intochat"))
        {
            return "/var/lib/intochat";
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, ".intochat");
    }
}

/// <summary>Process entrypoint bootstrap lifecycle (manifest daemon vs. standard host).</summary>
public interface IBootstrapStrategy : IAsyncDisposable
{
    string Name { get; }

    void ConfigureBuilder(WebApplicationBuilder builder);

    void OnApplicationBuilt(WebApplication app);

    void MarkIntentionalShutdown();
}

/// <summary>3-tier workload confinement (Native AOT core, C#/WASM micro-sandbox, Rootless OCI / Mesh Remote OCI).</summary>
public interface IIsolationStrategy
{
    string Name { get; }

    bool SupportsLocalOciContainers { get; }

    bool OffloadsOciToMesh { get; }

    void Register(IServiceCollection services, IConfiguration configuration);
}

/// <summary>Optional verifiable provenance anchor for 32-byte signed CommitCid Merkle roots (zero PII on-chain).</summary>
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

/// <summary>Compile-time environment profile uniting host bootstrap, storage, and workload isolation.</summary>
public sealed record EnvironmentProfile(
    string Name,
    SovereignHome Home,
    IBootstrapStrategy Bootstrap,
    IBrainStorageSuite? Storage = null,
    IIsolationStrategy? Isolation = null,
    ILedgerAnchorStrategy? LedgerAnchor = null);

/// <summary>Standard host-process / Portable USB / Aspire Dev / Cloud bootstrap strategy.</summary>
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
