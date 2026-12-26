using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;
using Microsoft.Software.Orleans.Filters;
using DigitalBrain.Engine;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Software.Orleans;
using Microsoft.Software.Orleans.Contracts;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Serialization;
#if !INTOCHAT_OS_AOT
using DashboardExtensions = Orleans.Dashboard.ServiceCollectionExtensions;
#endif

namespace Microsoft.Software.Orleans;

[SoftwarePackage("microsoft", "orleans", "1.0.0")]
public sealed class OrleansSoftware : ISoftware
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("microsoft", "orleans"), "1.0.0")
    {
        SoftwareType = typeof(OrleansSoftware),
        ContractsAssembly = typeof(IOrleansCluster).Assembly,
        ConfigureServicesAction = ConfigureServices,
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        HostAmbientContext.Store = OrleansRequestContextStore.Instance;
        HostSiloOrigin.ConfigureClusterSecret(configuration[$"{SoftwareConfiguration.Section(Descriptor.Id)}:ClusterOriginSecret"]);
        ContractGrainBridge.SetSiloDetector(static sp => sp.GetService<IGrainFactory>() is not null);

        var section = configuration.GetSection(SoftwareConfiguration.Section(Descriptor.Id));
        services.AddOptions<OrleansOptions>().Configure(opts =>
        {
            if (section[nameof(OrleansOptions.ClusterId)] is { Length: > 0 } clusterId) { opts.ClusterId = clusterId; }
            if (section[nameof(OrleansOptions.ServiceId)] is { Length: > 0 } serviceId) { opts.ServiceId = serviceId; }
            if (bool.TryParse(section[nameof(OrleansOptions.DashboardEnabled)], out var dash)) { opts.DashboardEnabled = dash; }
            if (section[nameof(OrleansOptions.DashboardBasePath)] is { Length: > 0 } basePath) { opts.DashboardBasePath = basePath; }
            if (section[nameof(OrleansOptions.AdvertisedAddress)] is { Length: > 0 } addr) { opts.AdvertisedAddress = addr; }
            if (int.TryParse(section[nameof(OrleansOptions.SiloPort)], out var siloPort)) { opts.SiloPort = siloPort; }
            if (int.TryParse(section[nameof(OrleansOptions.GatewayPort)], out var gwPort)) { opts.GatewayPort = gwPort; }
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OrleansOptions>, OrleansOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOrleansStorageProvider>(new InMemoryOrleansStorageProvider()));

        services.TryAddSingleton<HostCallerEdgeFilter>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, HostCallerEdgeFilter>(static sp => sp.GetRequiredService<HostCallerEdgeFilter>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOutgoingGrainCallFilter, HostCallerEdgeFilter>(static sp => sp.GetRequiredService<HostCallerEdgeFilter>()));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IIncomingGrainCallFilter, SiloAccessCallFilter>());

        services.TryAddSingleton<ICallerAmbient>(OrleansCallerAmbient.Instance);
        services.TryAddSingleton<ICallerCarrier>(OrleansCallerAmbient.Instance);
        services.AddNeuronProxies();
        services.TryAddSingleton<IOptions<BrainOptions>>(
            Options.Create(new BrainOptions { Learning = new LearningOptions { EnableCausalShortcuts = true } }));
        services.TryAddSingleton<ISignalStream, InMemorySignalStream>();
        services.TryAddSingleton<IGrainSignalSink, OrleansGrainSignalSink>();
        services.TryAddSingleton<IGrainBrainResolver, OrleansGrainBrainResolver>();
        services.Replace(ServiceDescriptor.Singleton<IIntoChatOSBrains, OrleansBrainProvider>());
        services.AddIntoChatOSValueTypeOrleansAotCodecs();
    }

    public static void ConfigureHost(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        HostAmbientContext.Store = OrleansRequestContextStore.Instance;
        HostSiloOrigin.ConfigureClusterSecret(builder.Configuration[$"{SoftwareConfiguration.Section(Descriptor.Id)}:ClusterOriginSecret"]);
        ContractGrainBridge.SetSiloDetector(static sp => sp.GetService<IGrainFactory>() is not null);
        ConfigureServices(builder.Services, builder.Configuration);
    }

    public static void AddDashboardServices(ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
#if !INTOCHAT_OS_AOT
        _ = DashboardExtensions.AddDashboard(silo);
#endif
    }

    public static void MapDashboard(WebApplication app, string routePrefix = "/orleans")
    {
        ArgumentNullException.ThrowIfNull(app);
#if !INTOCHAT_OS_AOT
        _ = DashboardExtensions.MapOrleansDashboard(app, routePrefix: routePrefix)
            .AddEndpointFilter(static (context, next) =>
                context.HttpContext.RequestServices.GetService<IntoChat.Sdk.Identity.Access.ICallerAmbient>()?.Current is not null
                    ? next(context)
                    : ValueTask.FromResult<object?>(Results.Unauthorized()));
#endif
    }

    public static void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
#if !INTOCHAT_OS_AOT
        var options = endpoints.ServiceProvider.GetService<IOptions<OrleansOptions>>()?.Value;
        if (options?.DashboardEnabled == true)
        {
            _ = DashboardExtensions.MapOrleansDashboard(endpoints, options.DashboardBasePath);
        }
#endif
    }
}
