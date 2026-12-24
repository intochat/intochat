using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Custody;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Host.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Mesh;

[SoftwarePackage("intochat", IMesh.ModuleId, "1.0.0")]
public sealed partial class MeshModule : ISoftware
{
    public const string ManifestName = IMesh.ModuleId;

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(MeshModule),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMesh).Assembly,
        Settings = [Setting.Of<MeshOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<MeshOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MeshOptions>>().Value);
        RegisterShardAndTrustServices(services);
        RegisterSyncClientServices(services);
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

    private static void RegisterSyncClientServices(IServiceCollection services)
    {
        _ = MeshEgress.AddMeshEgressClient(services, MeshPeerClient.DefaultEgressName, sp =>
        {
            var opts = sp.GetRequiredService<MeshOptions>();
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            var socksUri = !string.IsNullOrWhiteSpace(opts.Socks5ProxyUri) ? new Uri(opts.Socks5ProxyUri, UriKind.Absolute) : null;
            return new MeshPeerOptions(trust.EnsureLocalCertificate(), validator.Validate, socksUri, true, true, opts.Tls13Only);
        });

        services.TryAddSingleton(sp => new MeshPeerClient(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<MeshBrainReplicator>();
        services.TryAddSingleton<ContinuousMeshBackupCoordinator>();
        services.TryAddSingleton<MeshDirectEnvelopeTransport>();
        services.TryAddSingleton<IntoChat.Invocation.IDirectBrainEnvelopeTransport>(static sp => sp.GetRequiredService<MeshDirectEnvelopeTransport>());
    }
}
