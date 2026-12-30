using IntoChat.Invocation;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Software.Mesh.Internal;
using IntoChat.Sdk.Cloud.Mesh;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Sdk.Storage.Mesh;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.AI;
using IntoChat.Software.Mesh.Runtime.Mesh.Blobs;
using IntoChat.Software.Mesh.Runtime.Mesh.Domain;
using IntoChat.Software.Mesh.Runtime.Mesh.Mls;
using IntoChat.Software.Mesh.Runtime.Mesh.Neurons;
using IntoChat.Software.Mesh.Runtime.Mesh.Sync;
using IntoChat.Software.Mesh.Runtime.Mesh.Transport;
using IntoChat.Software;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Mesh;

[SoftwarePackage("intochat", IMesh.ModuleId, "1.0.0")]
public sealed partial class MeshSoftware : ISoftware
{
    public const string ManifestName = IMesh.ModuleId;

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Direct Peer Transport",
        Description = "Optional direct mTLS (:7443) peer-to-peer envelope transport, My Devices & Friends Mesh UI, and QR device pairing.",
        Category = SoftwareCategory.App,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MeshSoftware),
        NeuronTypes = [typeof(MeshDirectory), typeof(MeshSync), typeof(MeshDevicesScreen)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IMesh).Assembly,
        Provides = [new CapabilityId("mesh", 1)],
        Hosting = new SoftwareHosting(
            ResourceName: ManifestName,
            Endpoints: [new(ManifestName, TargetPort: 7443, HostPort: 7443)],
            Environment: new Dictionary<string, string>
            {
                ["IntoChatOS__Software__intochat__mesh__Enabled"] = "true",
                ["IntoChatOS__Software__intochat__mesh__MeshPort"] = "7443",
                ["IntoChatOS__Software__intochat__mesh__Tls13Only"] = "true",
            },
            ExplicitStart: true,
            OptionsSection: SoftwareConfiguration.Section(PackageId)),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = SoftwareConfiguration.Section(PackageId);
        _ = services.AddOptions<MeshOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MeshOptions>>().Value);

        services.TryAddSingleton(sp => new DynamicMeshTrustStore(
            sp.GetService<TimeProvider>() ?? TimeProvider.System,
            sp.GetService<IPayloadEnvelopeSealer>(),
            asyncHydrator: async (brainId, ct) =>
            {
                if (string.IsNullOrWhiteSpace(brainId)) { return null; }
                var grains = sp.GetService<Orleans.IGrainFactory>();
                if (grains is null) { return null; }
                return await grains.GetGrain<IMesh>($"{brainId}/{IMesh.DefaultKey}").Status().WaitAsync(ct).ConfigureAwait(false);
            }));

        services.TryAddSingleton(sp => new PinnedPeerCertificateValidator(
            sp.GetRequiredService<DynamicMeshTrustStore>().IsTrustedPeerSpki,
            sp.GetService<TimeProvider>() ?? TimeProvider.System));

        services.TryAddSingleton(sp =>
        {
            var trust = sp.GetRequiredService<DynamicMeshTrustStore>();
            return new CapabilityGrantVerifier(
                sp.GetService<TimeProvider>() ?? TimeProvider.System,
                trust);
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
        services.TryAddSingleton<IrohMeshTransport>(sp => new IrohMeshTransport(
            sp.GetRequiredService<DynamicMeshTrustStore>(),
            sp.GetRequiredService<MeshPeerClient>(),
            sp.GetRequiredService<CapabilityGrantVerifier>(),
            sp.GetService<IrohNodeHost>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton<IntoChat.Sdk.Identity.Relay.IDirectBrainEnvelopeTransport>(static sp => sp.GetRequiredService<IrohMeshTransport>());
        services.TryAddSingleton<IMlsGroupService, MlsGroupService>();
        services.TryAddSingleton<ZeroKnowledgeMailboxClient>();
        services.TryAddSingleton<MeshSyncQueue>();
        services.AddHostedService<MeshTrustStoreWarmupService>();
        services.AddHostedService<MeshSyncWorker>();
        services.TryAddSingleton<IPeerModelBlobSource, IrohBlobPeerModelSource>();
        services.TryAddSingleton<IntoChat.Sdk.Cloud.Mesh.IMeshSettingsPort, IntoChat.Software.Mesh.Runtime.Mesh.MeshSettingsPort>();
        RuntimeProtocol.Register(MeshDevicesScreenJsonContext.Default);
        ScreenPackageRegistry.Register(typeof(MeshDevicesScreen), static () => MeshDevicesScreen.Bundle);
        ScreenOperationsCatalog.RegisterScreenType(typeof(MeshDevicesScreen));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, MeshSettingsContributor>());
    }
}
