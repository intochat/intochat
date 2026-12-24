using IntoChat.Memory;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Configuration;
using IntoChat.Persistence.Memory;
using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace IntoChat.Software.IntoChat.Memory;

public sealed class MemoryOptions
{
    public int DefaultSearchLimit { get; set; } = 8;

    public int MaxTurnSummaryLength { get; set; } = 1_200;
}

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed partial class MemorySoftware : ISoftware<MemoryOptions>
{
    public const string ManifestName = "memory";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Memory",
        Description = "Private observer memory aggregate (IBrainMemory) backed by PostgreSQL FTS and embeddings.",
        Category = SoftwareCategory.System,
        Delivery = SoftwareDeliveryKind.BuiltIn,
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(MemorySoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IBrainMemory).Assembly,
        Settings = [Setting.Of<MemoryOptions>(ModuleConfiguration.ModuleOptionsSection(ManifestName))],
        Provides = [new CapabilityId("memory", 1)],
        ProvidedCapabilities = ["memory.store", "memory.search"],
        RequiredCapabilities = ["storage.sql"],
        Requires = [new SoftwareId("postgres", "postgres")],
        Hosting = new SoftwareHosting(
            ResourceName: ManifestName,
            OptionsSection: ModuleConfiguration.ModuleOptionsSection(ManifestName)),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var section = ModuleConfiguration.ModuleOptionsSection(ManifestName);
        _ = services.AddOptions<MemoryOptions>().BindConfiguration(section);
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MemoryOptions>>().Value);

        services.TryAddSingleton<IMemoryScopeAuthorizer, OwnerOnlyMemoryScopeAuthorizer>();
        services.TryAddSingleton<IBrainVectorStore>(static _ => new InMemoryBrainVectorStore());
        services.TryAddSingleton<IMemoryEmbedder>(sp => new HybridMemoryEmbedder(
            sp.GetServices<ILocalRuntime>(),
            sp,
            sp.GetRequiredService<ILogger<HybridMemoryEmbedder>>()));
        services.TryAddSingleton<IMemoryStore>(sp =>
            sp.GetService<NpgsqlDataSource>() is { } dataSource
                ? new PostgresMemoryStore(dataSource)
                : new InMemoryMemoryStore());
    }

    public static void ValidateOptions(OptionsBuilder<MemoryOptions> options)
        => options
            .Validate(o => o.DefaultSearchLimit is >= 1 and <= 64, "DefaultSearchLimit must be between 1 and 64.")
            .ValidateOnStart();
}
