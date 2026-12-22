using System.Reflection;
using IntoChat.OS.Capabilities;
using IntoChat.OS.Capabilities.Connections.Connectors;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
using IntoChat.OS.Host.Devices;
using IntoChat.OS.Host.Http.Surface;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ClickHouse;
using IntoChat.OS.Modules.Configuration;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Infrastructure.HostEdge;
using IntoChat.OS.Modules.Infrastructure.Qdrant;
using IntoChat.OS.Modules.Infrastructure.Storage;
using IntoChat.OS.Modules.LocalDisk;
using IntoChat.OS.Modules.Microsoft.Windows;
using IntoChat.OS.Modules.Notifications;
using IntoChat.OS.Modules.Postgres;
using IntoChat.OS.Modules.Postgres.Tables;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.OS.Modules.Sqlite;
using IntoChat.OS.Modules.Time;
using IntoChat.OS.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Infrastructure;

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
            Needs = [Need.Reminders, Need.State("sqlite"), Need.State("postgres"), Need.State("clickhouse")],
            SubModuleIds = ["postgres", "clickhouse", "sqlite", "qdrant", "relate", "cloud", "local-disk", "notifications", "host-edge", "time", "windows"],
            Settings =
            [
                Setting.Of<PostgresModuleOptions>(ModuleConfiguration.ModuleOptionsSection(PostgresHosting.ConnectionName)),
                Setting.Of<ClickHouseModuleOptions>(ModuleConfiguration.ModuleOptionsSection(ClickHouseHosting.ManifestName)),
                Setting.Of<SqliteModuleOptions>(ModuleConfiguration.ModuleOptionsSection(SqliteHosting.GrainType)),
                Setting.Of<NotificationsOptions>(ModuleConfiguration.ModuleOptionsSection(NotificationsHosting.ManifestName)),
                Setting.Of<TimeModuleOptions>(ModuleConfiguration.ModuleOptionsSection(TimeHosting.ModuleName)),
                Setting.Of<WindowsOptions>(ModuleConfiguration.ModuleOptionsSection(WindowsHosting.ManifestName)),
            ],
            ScopedSecrets = new Dictionary<string, IReadOnlyList<Secret>>(StringComparer.Ordinal)
            {
                [ClickHouseHosting.ManifestName] = [Secret.Named("connection-string")],
            },
            Integrations = [PostgresHosting.Integration, ClickHouseHosting.Integration],
            Connectors = [PostgresHosting.Connector, ClickHouseHosting.Connector, SqliteHosting.Connector, WindowsHosting.Connector],
        };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<IHardwareProbe, HardwareProbe>();
        services.TryAddSingleton(sp =>
        {
            var home = sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration);
            return new AtomicSqliteNeuronStore(Path.Combine(home.RootPath, "neurons.atomic.db"));
        });
        RegisterStorageStores(services, configuration);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, TableStorageHook>());
        services.TryAddSingleton<IConsentedFolderRootProvider, WindowsConsentedFolderRootProvider>();

        CloudHosting.ConfigureServices(services, configuration);
        HostEdgeHosting.ConfigureServices(services, configuration);
        QdrantHosting.ConfigureServices(services, configuration);
        RelateDbHosting.ConfigureServices(services, configuration);
        SqliteHosting.ConfigureServices(services, configuration);
        NotificationsHosting.ConfigureServices(services, configuration);

        if (LocalRunDefaults.IsEnabled(configuration, PostgresHosting.ConnectionName))
        {
            _ = services.AddPostgres();
        }

        if (LocalRunDefaults.IsEnabled(configuration, ClickHouseHosting.ManifestName))
        {
            ClickHouseHosting.ConfigureServices(services, configuration);
        }

        if ((OperatingSystem.IsWindows() || string.Equals(configuration[LocalRunDefaults.EnabledKey(WindowsHosting.ManifestName)], "true", StringComparison.OrdinalIgnoreCase))
            && LocalRunDefaults.IsEnabled(configuration, WindowsHosting.ManifestName))
        {
            WindowsHosting.ConfigureServices(services, configuration);
        }

        _ = services.AddModuleEndpoints(endpoints =>
        {
            NotificationsEndpoints.Map(endpoints);
            if ((OperatingSystem.IsWindows() || string.Equals(configuration[LocalRunDefaults.EnabledKey(WindowsHosting.ManifestName)], "true", StringComparison.OrdinalIgnoreCase))
                && LocalRunDefaults.IsEnabled(configuration, WindowsHosting.ManifestName))
            {
                WindowsEndpoints.Map(endpoints);
            }
        });
    }

    private static void RegisterStorageStores(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IGraphBCsrStore>(sp =>
            sp.GetService<SovereignGraphBCsrStore>()
            ?? new SovereignGraphBCsrStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration), sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton<ICompactableVectorStore>(sp =>
            sp.GetService<SlabBrainVectorStore>()
            ?? new SlabBrainVectorStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration), sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(sp => sp.GetService<SqliteBrainGraphStore>() ?? new SqliteBrainGraphStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration)));
        services.TryAddSingleton<IBrainGraphStore>(sp =>
            sp.GetService<RelateDbBrainGraphStore>()
            ?? new RelateDbBrainGraphStore(sp.GetRequiredService<IRelateGraphs>(), sp.GetRequiredService<SqliteBrainGraphStore>(), sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration), sp.GetService<IMasterKeyCustody>()));
        services.TryAddSingleton(sp => sp.GetService<SqliteTableStore>() ?? new SqliteTableStore(sp.GetService<SovereignHome>() ?? SovereignHome.Resolve(configuration)));
        if (!string.Equals(configuration[LocalRunDefaults.EnabledKey("postgres")], "true", StringComparison.OrdinalIgnoreCase))
        {
            services.TryAddSingleton<ITableStore>(static sp => sp.GetRequiredService<SqliteTableStore>());
        }
    }
}
