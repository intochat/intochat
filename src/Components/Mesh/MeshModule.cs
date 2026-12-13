using DigitalBrain.Capabilities.Http;
using DigitalBrain.Capabilities.Mesh;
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

        services.TryAddSingleton(sp => new CapabilityGrantVerifier(sp.GetService<TimeProvider>() ?? TimeProvider.System));
        services.TryAddSingleton(sp => new MeshPeerClient(sp.GetService<IEgress>() ?? Egress.PublicOnly));
        services.TryAddSingleton<MeshBrainReplicator>();
        services.TryAddSingleton<MeshComputeRouter>();
    }
}
