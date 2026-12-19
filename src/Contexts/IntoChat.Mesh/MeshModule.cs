using System.Security.Cryptography;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Graph;
using DigitalBrain.Identity.Local.Custody;
using DigitalBrain.Modules;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Runtime.Http.Mesh;
using IntoChat.Mesh.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Mesh;

[Module(ManifestName)]
public sealed class MeshModule : Module
{
    public const string ManifestName = IMesh.ModuleId;

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [Setting.Of<MeshOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts => typeof(IMesh).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<MeshOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MeshOptions>>().Value);
        RegisterShardAndTrustServices(services);
        RegisterDecentralizedMeshServices(services);
        RegisterMeshClientAndSupervisors(services);
    }

    private static void RegisterShardAndTrustServices(IServiceCollection services)
    {
        services.TryAddSingleton<IMeshShardStore>(sp =>
        {
            var opts = sp.GetRequiredService<MeshOptions>();
            return !string.IsNullOrWhiteSpace(opts.ShardStorageDirectory)
                ? new FileSystemMeshShardStore(opts.ShardStorageDirectory, opts.MaxHostedBytesPerPeer)
                : new InMemoryMeshShardStore(opts.MaxHostedBytesPerPeer);
        });

        services.TryAddSingleton(sp => new DynamicMeshTrustStore(
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            sp.GetService<IMasterKeyCustody>()));

        services.TryAddSingleton(sp => new PinnedPeerCertificateValidator(
            sp.GetRequiredService<DynamicMeshTrustStore>().IsTrustedPeerSpki,
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new CapabilityGrantVerifier(
                sp.GetService<TimeProvider>() ?? TimeProvider.System,
                issuerTrustPredicate: trust.IsTrustedGrantIssuer,
                minimumRevocationEpochLookup: trust.GetMinimumRevocationEpoch);
        });
    }

    private static void RegisterDecentralizedMeshServices(IServiceCollection services)
    {
        services.TryAddSingleton<ICapabilityChainVerifier>(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new UcanCapabilityChainVerifier(brainId => trust.GetMinimumRevocationEpoch(brainId.Value));
        });

        services.TryAddSingleton<SystematicReedSolomonCodec>();
        services.TryAddSingleton<IProofOfStorageVerifier>(sp => sp.GetRequiredService<SystematicReedSolomonCodec>());
        services.TryAddSingleton<ReciprocityLedger>();
        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new SplitKeyspaceKadRouter(SHA256.HashData(trust.LocalNodeTlsSpki));
        });
        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new TreeKemSharedSpaceCoordinator("default-mesh-space", trust.LocalBrainDid.Value);
        });
        services.TryAddSingleton<QuicMeshTransport>();
        services.TryAddSingleton<FeldmanVssRecovery>();
        services.TryAddSingleton<CasRepairCoordinator>();
        services.TryAddSingleton<SovereignCasGarbageCollector>();
        services.TryAddSingleton<IKnowledgeOverlayGraph>(_ => new TwoTierKnowledgeOverlayGraph());
    }

    private static void RegisterMeshClientAndSupervisors(IServiceCollection services)
    {
        _ = services.AddMeshEgressClient(MeshPeerClient.DefaultEgressName, sp =>
        {
            var opts = sp.GetRequiredService<MeshOptions>();
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            Uri? socksUri = !string.IsNullOrWhiteSpace(opts.Socks5ProxyUri) ? new Uri(opts.Socks5ProxyUri, UriKind.Absolute) : null;
            return new MeshPeerOptions(trust.EnsureLocalCertificate(), validator.Validate, socksUri, true, true, opts.Tls13Only);
        });

        services.TryAddSingleton(sp => new MeshPeerClient(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<StunHolePuncher>();
        services.TryAddSingleton<BlindMeshRelay>();
        services.TryAddSingleton<UserspaceWireGuardTunnelSupervisor>();
        services.TryAddSingleton<MeshBrainReplicator>();
        services.TryAddSingleton<ContinuousMeshBackupCoordinator>();
        services.TryAddSingleton<MeshDirectEnvelopeTransport>();
        services.TryAddSingleton<LanMeshBeacon>();
        _ = services.AddHostedService(sp => sp.GetRequiredService<LanMeshBeacon>());
    }
}
