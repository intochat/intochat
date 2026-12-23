using System.Reflection;
using IntoChat.Capabilities;
using IntoChat.Host.Devices;
using IntoChat.Host.Http.Surface;
using IntoChat.Mesh;
using IntoChat.Modules;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Configuration;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.Notifications;
using IntoChat.Modules.Postgres;
using IntoChat.Modules.Postgres.Tables;
using IntoChat.Modules.RelateDb;
using IntoChat.Modules.Time;
using IntoChat.Software;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Infrastructure;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class InfrastructureModule : ISoftware
{
    public const string ManifestName = "infrastructure";

    public static Assembly? Contracts => typeof(IHardwareProbe).Assembly;

    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("intochat", ManifestName), "1.0.0")
    {
        SoftwareType = typeof(InfrastructureModule),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = Contracts,
        Provides = [Capability.Storage.V1],
        Needs = [Need.Reminders, Need.State("postgres")],
        SubModuleIds = ["postgres", "relate", "cloud", "local-disk", "notifications", "time", MeshModule.ManifestName],
        Settings =
        [
            Setting.Of<PostgresModuleOptions>(ModuleConfiguration.ModuleOptionsSection(PostgresHosting.ConnectionName)),
            Setting.Of<NotificationsOptions>(ModuleConfiguration.ModuleOptionsSection(NotificationsHosting.ManifestName)),
            Setting.Of<TimeModuleOptions>(ModuleConfiguration.ModuleOptionsSection(TimeHosting.ModuleName)),
            Setting.Of<MeshOptions>(ModuleConfiguration.ModuleOptionsSection(MeshModule.ManifestName)),
        ],
        Integrations = [PostgresHosting.Integration],
        Connectors = [PostgresHosting.Connector],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RegisterStorageStores(services);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAppStorageHook, TableStorageHook>());

        RelateDbHosting.ConfigureServices(services, configuration);
        NotificationsHosting.ConfigureServices(services, configuration);
        MeshModule.ConfigureServices(services, configuration);

        if (ModuleConfiguration.IsEnabled(configuration, PostgresHosting.ConnectionName))
        {
            _ = services.AddPostgres();
        }

        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }

    private static void RegisterStorageStores(IServiceCollection services)
    {
        services.TryAddSingleton<IGraphBCsrStore>(static sp =>
            sp.GetService<Npgsql.NpgsqlDataSource>() is { } ds
                ? new IntoChat.Persistence.Postgres.PostgresGraphBCsrStore(ds)
                : new IntoChat.Persistence.Postgres.InMemoryGraphBCsrStore());
        services.TryAddSingleton<IBrainGraphStore>(sp =>
            sp.GetService<RelateDbBrainGraphStore>()
            ?? new RelateDbBrainGraphStore(
                sp.GetRequiredService<IRelateGraphs>(),
                sp.GetService<Npgsql.NpgsqlDataSource>() is { } ds
                    ? new PostgresBrainGraphStore(ds)
                    : null));
    }
}
