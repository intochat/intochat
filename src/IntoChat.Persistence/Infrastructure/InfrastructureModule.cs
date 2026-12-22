using System.Reflection;
using IntoChat.Capabilities;
using IntoChat.Capabilities.Connections.Connectors;
using IntoChat.Host.Configuration;
using IntoChat.Host.Custody;
using IntoChat.Host.Devices;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.Storage;
using IntoChat.Host.Strategies;
using IntoChat.Mesh;
using IntoChat.Modules;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps;
using IntoChat.Modules.ClickHouse;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Devices;
using IntoChat.Modules.Infrastructure.Qdrant;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.LocalDisk;
using IntoChat.Modules.Notifications;
using IntoChat.Modules.Postgres;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Modules.RelateDb;
using IntoChat.Modules.Time;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Infrastructure;

[Module(ManifestName)]
public sealed partial class InfrastructureModule : IModule
{
    public const string ManifestName = "infrastructure";

    public static Assembly? Contracts => typeof(IHardwareProbe).Assembly;

    private static ModuleDescriptor ConfigureDescriptor(ModuleDescriptor descriptor)
        => descriptor with
        {
            ContractsAssembly = Contracts,
            Provides = [Capability.Storage.V1],
            Needs = [Need.Reminders, Need.State("postgres"), Need.State("clickhouse")],
            SubModuleIds = ["postgres", "clickhouse", "qdrant", "relate", "cloud", "local-disk", "notifications", "time", MeshModule.ManifestName],
            Settings =
            [
                Setting.Of<PostgresModuleOptions>(ModuleConfiguration.ModuleOptionsSection(PostgresHosting.ConnectionName)),
                Setting.Of<ClickHouseModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ClickHouseHosting.ManifestName)),
                Setting.Of<NotificationsOptions>(ModuleConfiguration.ModuleOptionsSection(NotificationsHosting.ManifestName)),
                Setting.Of<TimeModuleOptions>(ModuleConfiguration.ModuleOptionsSection(TimeHosting.ModuleName)),
                Setting.Of<MeshOptions>(ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName)),
            ],
            ScopedSecrets = new Dictionary<string, IReadOnlyList<Secret>>(StringComparer.Ordinal)
            {
                [ClickHouseHosting.ManifestName] = [Secret.Named("connection-string")],
            },
            Integrations = [PostgresHosting.Integration, ClickHouseHosting.Integration],
            Connectors = [PostgresHosting.Connector, ClickHouseHosting.Connector],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterStorageStores(services, configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, TableStorageHook>());

        CloudHosting.ConfigureServices(services, configuration);
        QdrantHosting.ConfigureServices(services, configuration);
        RelateDbHosting.ConfigureServices(services, configuration);
        NotificationsHosting.ConfigureServices(services, configuration);
        MeshModule.ConfigureServices(services, configuration);

        if (LocalRunDefaults.IsEnabled(configuration, PostgresHosting.ConnectionName))
        {
            _ = services.AddPostgres();
        }

        if (LocalRunDefaults.IsEnabled(configuration, ClickHouseHosting.ManifestName))
        {
            ClickHouseHosting.ConfigureServices(services, configuration);
        }

        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }

    private static void RegisterStorageStores(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGraphBCsrStore>(sp =>
            sp.GetService<SovereignGraphBCsrStore>()
            ?? new SovereignGraphBCsrStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration), sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<ICompactableVectorStore>(sp =>
            sp.GetService<SlabBrainVectorStore>()
            ?? new SlabBrainVectorStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration), sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<InMemoryBrainGraphStore>();
        services.TryAddSingleton<IBrainGraphStore>(sp =>
            sp.GetService<RelateDbBrainGraphStore>()
            ?? new RelateDbBrainGraphStore(
                sp.GetRequiredService<IRelateGraphs>(),
                sp.GetService<Npgsql.NpgsqlDataSource>() is { } ds
                    ? new PostgresBrainGraphStore(ds)
                    : sp.GetRequiredService<InMemoryBrainGraphStore>(),
                sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration),
                sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<InMemoryTableStore>();
        if (!string.Equals(configuration[LocalRunDefaults.EnabledKey("postgres")], "true", StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<ITableStore>(static sp => sp.GetRequiredService<InMemoryTableStore>());
        }
    }
}
