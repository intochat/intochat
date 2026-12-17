using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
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
        services.AddOptions<MeshOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MeshOptions>>().Value);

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

        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new PinnedPeerCertificateValidator(
                trust.IsTrustedPeerSpki,
                sp.GetService<TimeProvider>() ?? TimeProvider.System);
        });

        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new CapabilityGrantVerifier(
                sp.GetService<TimeProvider>() ?? TimeProvider.System,
                issuerTrustPredicate: trust.IsTrustedGrantIssuer,
                minimumRevocationEpochLookup: trust.GetMinimumRevocationEpoch);
        });

        services.AddMeshEgressClient(MeshPeerClient.DefaultEgressName, sp =>
        {
            var opts = sp.GetRequiredService<MeshOptions>();
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            Uri? socksUri = !string.IsNullOrWhiteSpace(opts.Socks5ProxyUri) ? new Uri(opts.Socks5ProxyUri, UriKind.Absolute) : null;
            return new MeshPeerOptions(
                ClientCertificate: trust.EnsureLocalCertificate(),
                ValidateServerCertificate: validator.Validate,
                LoopbackSocks5ProxyUri: socksUri,
                AllowLoopbackDirect: true,
                AllowWireGuardUlaAndPrivateLan: true,
                Tls13Only: opts.Tls13Only);
        });

        services.TryAddSingleton(sp => new MeshPeerClient(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<StunHolePuncher>();
        services.TryAddSingleton<BlindMeshRelay>();
        services.TryAddSingleton<UserspaceWireGuardTunnelSupervisor>();
        services.TryAddSingleton<MeshBrainReplicator>();
        services.TryAddSingleton<ContinuousMeshBackupCoordinator>();
        services.TryAddSingleton<MeshDirectEnvelopeTransport>();
        services.TryAddSingleton<LanMeshBeacon>();
        services.AddHostedService(sp => sp.GetRequiredService<LanMeshBeacon>());
    }
}
