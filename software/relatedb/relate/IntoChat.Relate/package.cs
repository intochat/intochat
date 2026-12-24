using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.Notifications;
using IntoChat.Modules.RelateDb;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Relatedb.Relate;

[SoftwarePackage("relatedb", "relate", "1.0.0")]
public sealed class RelateSoftware : ISoftware
{
    public static readonly SoftwareId PackageId = new("relatedb", "relate");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(RelateSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IntoChat.Modules.RelateDb.IRelateGraph).Assembly,
        Title = "RelateDB Property Graph",
        Description = "Idempotent IRelateGraph property graph engine for personal memory topology over FastCDC CIDs.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidedCapabilities = ["storage.graph"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        RelateDbHosting.ConfigureServices(services, configuration);
        NotificationsHosting.ConfigureServices(services, configuration);
        services.TryAddSingleton<IBrainGraphStore>(static sp =>
            sp.GetService<RelateDbBrainGraphStore>()
            ?? new RelateDbBrainGraphStore(sp.GetRequiredService<IRelateGraphs>(), fallback: null));
        _ = services.AddModuleEndpoints(NotificationsEndpoints.Map);
    }
}
