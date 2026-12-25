using IntoChat.Capabilities;
using IntoChat.Modules.AI.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Memory;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class MemorySoftware : ISoftware<MemoryOptions, MemoryOptionsValidator>
{
    public const string ManifestName = "memory";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Memory",
        Description = "Private observer memory aggregate (IBrainMemory) over IMemoryStore and IRelateGraph.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MemorySoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IBrainMemory).Assembly,
        Provides = [new CapabilityId("memory", 1)],
        ProvidedCapabilities = ["memory.store", "memory.search"],
        RequiredCapabilities = ["storage.sql"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };

    public static void BindOptions(MemoryOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IMemoryScopeAuthorizer, LatticeMemoryScopeAuthorizer>();
        services.TryAddSingleton<IMemoryEmbedder, SemanticProcrustesEmbedder>();
        services.TryAddSingleton<QdrantMemoryVectorIndex>();
        services.TryAddSingleton<ZettelkastenGraphStore>();
        services.TryAddSingleton<IMemoryStore, HybridVectorMemoryStore>();
    }
}
