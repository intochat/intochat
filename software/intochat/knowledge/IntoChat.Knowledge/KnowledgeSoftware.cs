using IntoChat.Capabilities;
using IntoChat.Knowledge.Contracts;
using IntoChat.AI.Resonance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Knowledge;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class KnowledgeSoftware : ISoftware<KnowledgeOptions, KnowledgeOptionsValidator>
{
    public const string ManifestName = "knowledge";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Knowledge",
        Description = "Observer-invariant Graph B Knowledge Graph, Resonance Field, and PortableKnowledgeGraph v2 substrate.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(KnowledgeSoftware),
        NeuronTypes = [typeof(DecisionGateNeuron), typeof(KnowledgeGraphNeuron), typeof(ResonanceFieldNeuron)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IKnowledgeGraph).Assembly,
        Provides = [new CapabilityId("knowledge", 1)],
        ProvidedCapabilities = ["knowledge.graph", "knowledge.resonance", "knowledge.packs"],
        RequiredCapabilities = ["storage.graphb"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };

    public static void BindOptions(KnowledgeOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var home = IntoChat.Host.Strategies.SovereignHome.Resolve(configuration);
        if (!home.IsInMemory)
        {
            services.PostConfigure<KnowledgeOptions>(opts =>
            {
                if (string.IsNullOrWhiteSpace(opts.CsrStoreDirectory))
                {
                    opts.CsrStoreDirectory = Path.Combine(home.RootPath, "data", "knowledge", "csr");
                }

                if (string.IsNullOrWhiteSpace(opts.DecisionGateStoreDirectory))
                {
                    opts.DecisionGateStoreDirectory = Path.Combine(home.RootPath, "data", "knowledge", "gates");
                }
            });
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IGraphBCsrStore, FileSystemGraphBCsrStore>();
        services.TryAddSingleton<DecisionGateSnapshotStore>();
        services.TryAddSingleton<KnowledgeArenaHost>();
        services.TryAddSingleton<DecisionGateHost>();
        services.TryAddSingleton<ManifestKnowledgeLoader>();
    }
}
