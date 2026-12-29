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
using Microsoft.Software.Orleans.Internal;
using Microsoft.Software.Orleans.Kernel;
using Microsoft.Software.Orleans.Time;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Hosting;
using Orleans.Serialization;
#if !INTOCHAT_OS_AOT
using DashboardExtensions = Orleans.Dashboard.ServiceCollectionExtensions;
#endif

namespace Microsoft.Software.Orleans;

[SoftwarePackage("microsoft", "orleans", "1.0.0")]
public sealed class OrleansSoftware : ISoftware<OrleansOptions, OrleansOptionsValidator>
{
    public static SoftwareDescriptor Descriptor { get; } = new(new SoftwareId("microsoft", "orleans"), "1.0.0")
    {
        SoftwareType = typeof(OrleansSoftware),
        NeuronTypes =
        [
            typeof(ClusterHealth),
            typeof(DurableReminder),
            typeof(ActivationTimer),
            typeof(InstanceDirectory),
            typeof(InstanceTypes),
            typeof(CompiledTypeTable),
            typeof(BrainTypeTable),
        ],
        ContractsAssembly = typeof(IOrleansCluster).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "Microsoft Orleans Runtime",
        Description = "Microsoft Orleans virtual actor silo hosting, grain storage, timers, reminders, and DigitalBrain runtime.",
        Isolation = SoftwareIsolation.HostTrusted,
    };

    public static void BindOptions(OrleansOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        HostAmbientContext.Store = OrleansRequestContextStore.Instance;
        HostSiloOrigin.ConfigureClusterSecret(configuration[$"{SoftwareConfiguration.Section(Descriptor.Id)}:ClusterOriginSecret"]);
        ContractGrainBridge.SetSiloDetector(static sp => sp.GetService<IGrainFactory>() is not null);

        var section = configuration.GetSection(SoftwareConfiguration.Section(Descriptor.Id));
        services.AddOptions<OrleansOptions>().Configure(opts => BindOptions(opts, section));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<OrleansOptions>, OrleansOptionsValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IOrleansStorageProvider>(new InMemoryOrleansStorageProvider()));
        services.TryAddSingleton<OrleansBrainFactory>();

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
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IntoChat.Sdk.Connectors.IDevStackServiceContributor, OrleansDevStackContributor>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IntoChat.Sdk.Settings.ISettingsContributor, OrleansSettingsContributor>());
    }

    public static void ConfigureSilo(ISiloBuilder silo, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(silo);
        ArgumentNullException.ThrowIfNull(configuration);
        _ = silo.UseDigitalBrainOrleans();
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
            _ = DashboardExtensions.MapOrleansDashboard(endpoints, options.DashboardBasePath)
                .AddEndpointFilter(static (context, next) =>
                    context.HttpContext.RequestServices.GetService<IntoChat.Sdk.Identity.Access.ICallerAmbient>()?.Current is not null
                        ? next(context)
                        : ValueTask.FromResult<object?>(Results.Unauthorized()));
        }
#endif
    }
}
