using IntoChat.Capabilities;
using IntoChat.Memory;
using IntoChat.Modules;
using IntoChat.Modules.AI.Resonance;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace IntoChat.Data;

[SoftwarePackage("postgres", ManifestName, "1.0.0")]
public sealed class PostgresSoftware : ISoftware<PostgresDataOptions, PostgresDataOptionsValidator>
{
    public const string ManifestName = "postgres";

    public static string? LegacyModuleKey => "postgres";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("postgres", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(PostgresSoftware),
        ConfigureServicesAction = ConfigureServices,
        Provides = [Capability.Storage.V1],
        Needs = [Need.State("postgres")],
    };

    public static void BindOptions(PostgresDataOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<IGraphBCsrStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new GraphBCsrPostgresStore(ds)
                : new InMemoryGraphBCsrStore());

        services.TryAddSingleton<IMemoryStore>(static sp =>
            sp.GetService<NpgsqlDataSource>() is { } ds
                ? new PostgresMemoryStore(ds)
                : new InMemoryMemoryStore());
    }
}

[SoftwarePackage("relatedb", ManifestName, "1.0.0")]
public sealed class RelateSoftware : ISoftware
{
    public const string ManifestName = "relate";

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("relatedb", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(RelateSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IntoChat.Modules.RelateDb.IRelateGraph).Assembly,
        Provides = [Capability.Storage.V1],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
    }
}
