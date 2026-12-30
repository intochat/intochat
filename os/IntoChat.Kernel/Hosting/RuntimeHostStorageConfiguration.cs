using IntoChat.Host.Configuration;
using Microsoft.Software.Orleans;
using Microsoft.Software.Orleans.Boot;
using IntoChat.Sdk.Orleans;
using Microsoft.Extensions.Options;
using Orleans.Configuration;

namespace IntoChat.Runtime.Hosting;

internal static class RuntimeHostStorageConfiguration
{
    public static void LoadOptionalConfigurationFile(IConfigurationBuilder configuration)
    {
        if (configuration is IConfiguration config && config[RuntimeHostExtensions.ConfigurationFileKey] is { Length: > 0 } configurationFile)
        {
            _ = configuration.AddJsonFile(configurationFile, optional: false, reloadOnChange: false);
        }
    }

    public static void ConfigureShutdownTimeout(IHostApplicationBuilder builder)
        => _ = builder.Services.AddOptions<HostOptions>().Configure<IOptions<GrainCollectionOptions>, IConfiguration>(
            static (options, grains, configuration) =>
                options.ShutdownTimeout = RuntimeHostExtensions.ShutdownTimeout(configuration.GetValue<TimeSpan?>("IntoChatOS:Http:DrainDelay"), grains.Value.DeactivationTimeout));

    public static void ConfigureOrleansStorageProvider(ISiloBuilder silo, IConfiguration configuration)
    {
        if (string.Equals(configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            new InMemoryOrleansStorageProvider().Configure(silo, configuration);
            return;
        }

        var providers = CollectStorageProviders(silo);
        var selected = providers
            .OrderByDescending(static p => p.Priority)
            .FirstOrDefault(p => p.CanConfigure(configuration))
            ?? new InMemoryOrleansStorageProvider();

        selected.Configure(silo, configuration);
    }

    public static void ConfigureSingleSiloTimeouts(ISiloBuilder silo, IHostApplicationBuilder builder)
    {
        if (string.Equals(builder.Configuration["IntoChatOS:Storage:UseInMemory"], "true", StringComparison.OrdinalIgnoreCase))
        {
            _ = silo.UseDynamicLocalhostClustering(builder.Configuration);
        }

        var isDevelopment = builder.Environment.IsDevelopment();
        var topology = builder.Configuration[IntoChatOSNames.TopologyKey];
        var isLocalhostSingleSilo = IntoChatOSNames.IsSovereignTopology(topology)
            || string.Equals(topology, IntoChatOSNames.TopologyLocal, StringComparison.OrdinalIgnoreCase);
        _ = silo.Configure<ClusterMembershipOptions>(membership =>
            OrleansHostHostingExtensions.ConfigureSingleSiloMembership(membership, isDevelopment, isLocalhostSingleSilo));
        if (!isLocalhostSingleSilo) { return; }
        _ = silo.Configure<SiloMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : msg.ResponseTimeout);
        _ = silo.Configure<ClientMessagingOptions>(static msg => msg.ResponseTimeout = msg.ResponseTimeout < TimeSpan.FromMinutes(2) ? TimeSpan.FromMinutes(2) : msg.ResponseTimeout);
    }

    private static List<IOrleansStorageProvider> CollectStorageProviders(ISiloBuilder silo)
    {
        var providers = new List<IOrleansStorageProvider>();
#if INTOCHAT_OS_AZURE_STORAGE
        providers.Add(new AzureStorageOrleansStorageProvider());
#endif
        foreach (var descriptor in silo.Services)
        {
            if (descriptor.ServiceType != typeof(IOrleansStorageProvider))
            {
                continue;
            }

            if (descriptor.ImplementationInstance is IOrleansStorageProvider instance)
            {
                providers.Add(instance);
            }
        }

        return providers;
    }
}
