using IntoChat.Capabilities;
using IntoChat.Capabilities.Http;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Custody;
using IntoChat.Host.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Modules;
using IntoChat.Modules.Configuration;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Mesh;

[SoftwarePackage("intochat", IMesh.ModuleId, "1.0.0")]
public sealed partial class MeshSoftware : ISoftware<MeshOptions>
{
    public const string ManifestName = IMesh.ModuleId;

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Direct Peer Transport",
        Description = "Optional direct mTLS (:7443) peer-to-peer envelope transport and device pairing.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MeshSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMesh).Assembly,
        Settings = [Setting.Of<MeshOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Provides = [new CapabilityId("mesh", 1)],
        Hosting = new SoftwareHosting(
            ResourceName: ManifestName,
            Endpoints: [new(ManifestName, TargetPort: 7443, HostPort: 7443)],
            Environment: new Dictionary<string, string>
            {
                ["IntoChatOS__Modules__mesh__Options__Enabled"] = "true",
                ["IntoChatOS__Modules__mesh__Options__MeshPort"] = "7443",
                ["IntoChatOS__Modules__mesh__Options__Tls13Only"] = "true",
            },
            ExplicitStart: true,
            OptionsSection: ModuleConfiguration.ModuleOptionsSection(ManifestName)),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<MeshOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MeshOptions>>().Value);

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

        _ = MeshEgress.AddMeshEgressClient(services, MeshPeerClient.DefaultEgressName, sp =>
        {
            var opts = sp.GetRequiredService<MeshOptions>();
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            var validator = sp.GetRequiredService<PinnedPeerCertificateValidator>();
            var socksUri = !string.IsNullOrWhiteSpace(opts.Socks5ProxyUri) ? new Uri(opts.Socks5ProxyUri, UriKind.Absolute) : null;
            return new MeshPeerOptions(trust.EnsureLocalCertificate(), validator.Validate, socksUri, true, true, opts.Tls13Only);
        });

        services.TryAddSingleton(sp => new MeshPeerClient(sp.GetRequiredService<IEgress>()));
        services.TryAddSingleton<MeshDirectEnvelopeTransport>();
        services.TryAddSingleton<IntoChat.Relay.IDirectBrainEnvelopeTransport>(static sp => sp.GetRequiredService<MeshDirectEnvelopeTransport>());
    }
}
