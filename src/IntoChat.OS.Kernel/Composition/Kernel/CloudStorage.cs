using Azure.Storage.Blobs;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Runtime.Orleans.Azure;
using IntoChat.OS.Host.Cluster;
using IntoChat.OS.Host.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Orleans.Configuration;
using Orleans.Hosting;
using Orleans.Journaling;
using Orleans.Storage;

namespace IntoChat.OS.Kernel.Composition.Kernel;

// What the os adds on top of Azure / Azurite storage (03-12): the grain state stays in the deployment's container (the module
// option, "os-state" by default, an install's per-format container), and the platform's deployment identity and cookie
// keys keep reaching that container through the keyed grain-state blob clients. When a local/local+cloud run explicitly supplies
// IntoChatOS:Cloud:Storage (for example, Aspire AppHost running the Azurite Docker emulator with a persistent volume),
// platform and module grain storage + reminders switch to Azure Blob / Table over Azurite while keeping local topology features.
internal static class CloudStorage
{
    private static readonly string[] Stores = [IntoChatOSNames.PlatformGrainStorage];

    public static bool IsCloud(IServiceCollection services)
        => services.Any(descriptor => !descriptor.IsKeyedService && descriptor.ImplementationInstance is CloudProfile);

    public static void PreConfigureAzuriteSilo(ISiloBuilder silo)
    {
        ArgumentNullException.ThrowIfNull(silo);
        if (IsCloud(silo.Services)
            || silo.Services.Any(static d => d.ServiceType == typeof(AzuriteJournalingPreConfigured)))
        {
            return;
        }

        var connection = silo.Configuration[IntoChatOSNames.CloudStorageConfigurationKey];
        if (string.IsNullOrWhiteSpace(connection)
            || CloudStorageAccount.TryParse(connection, out _, OsRuntimeOptions.Value) is not { } account)
        {
            return;
        }

        silo.Services.AddSingleton(new AzuriteJournalingPreConfigured());
        silo.Services.TryAddSingleton(account);

        silo.AddAzureBlobJournalStorage(options =>
        {
            options.ContainerName = $"{IntoChatOSNames.GrainStateContainer}-wal";
            options.BlobServiceClient = account.Blobs();
        });
        silo.AddAzureQueueStreams(BrainStorageHosting.StreamProviderName, optionsBuilder =>
        {
            optionsBuilder.Configure(aq => aq.QueueServiceClient = account.Queues());
        });
        silo.AddAzureBlobGrainStorage("PubSubStore", options => options.Configure<IOptions<OrleansOptions>>((o, module) =>
        {
            o.BlobServiceClient = account.Blobs();
            o.ContainerName = $"{module.Value.GrainStateContainer}-pubsub";
        }));
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration? configuration = null)
    {
        if (IsCloud(services))
        {
            BindKeyedGrainStateClients(services);
            return;
        }

        var connection = configuration?[IntoChatOSNames.CloudStorageConfigurationKey];
        if (string.IsNullOrWhiteSpace(connection)
            || CloudStorageAccount.TryParse(connection, out _, OsRuntimeOptions.Value) is not { } account)
        {
            return;
        }

        services.TryAddSingleton(account);
        BindLocalAzuriteGrainStorage(services, account);
        BindKeyedGrainStateClients(services);
    }

    private static void BindKeyedGrainStateClients(IServiceCollection services)
    {
        foreach (var name in Stores)
        {
            services.AddOptions<AzureBlobStorageOptions>(name).Configure<IOptions<OrleansOptions>>(
                static (options, module) => options.ContainerName = module.Value.GrainStateContainer);
        }
        services.AddKeyedSingleton(IntoChatOSNames.GrainState, static (services, _) =>
            services.GetRequiredService<CloudStorageAccount>().Blobs());
        services.AddKeyedSingleton<BlobContainerClient>(IntoChatOSNames.GrainState, static (services, _) =>
            services.GetRequiredKeyedService<BlobServiceClient>(IntoChatOSNames.GrainState).GetBlobContainerClient(
                services.GetRequiredService<IOptions<OrleansOptions>>().Value.GrainStateContainer));
    }

    private static void BindLocalAzuriteGrainStorage(IServiceCollection services, CloudStorageAccount account)
    {
        var context = services.LastOrDefault(d => d.ServiceType == typeof(TopologyContext) && !d.IsKeyedService)?.ImplementationInstance as TopologyContext;
        var stores = new HashSet<string>(StringComparer.Ordinal) { IntoChatOSNames.PlatformGrainStorage };
        if (context is not null)
        {
            foreach (var need in context.Modules.SelectMany(static m => m.Needs)
                .Where(static n => n.Kind == NeedKind.State && !string.IsNullOrWhiteSpace(n.Name) && n.Name != IntoChatOSNames.ClusterGrainStorage))
            {
                stores.Add(need.Name!);
            }
        }

        foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IGrainStorage) && d.ServiceKey is string key && stores.Contains(key)).ToArray())
        {
            services.Remove(descriptor);
        }
        services.RemoveAll<IReminderTable>();

        var silo = new ServicesSiloBuilder(services, configuration: null);
        foreach (var name in stores)
        {
            silo.AddAzureBlobGrainStorage(name, options => options.Configure<IOptions<OrleansOptions>>((o, module) =>
            {
                o.BlobServiceClient = account.Blobs();
                o.ContainerName = module.Value.GrainStateContainer;
            }));
        }
        silo.UseAzureTableReminderService(options => options.Configure(o => o.TableServiceClient = account.Tables()));

        if (!services.Any(static d => d.ServiceType == typeof(AzuriteJournalingPreConfigured)))
        {
            services.AddSingleton(new AzuriteJournalingPreConfigured());
            foreach (var descriptor in services.Where(static d =>
                d.ServiceType == typeof(IJournalStorageProvider)
                || (d.IsKeyedService && Equals(d.ServiceKey, BrainStorageHosting.StreamProviderName))
                || (d.ServiceType == typeof(IGrainStorage) && Equals(d.ServiceKey, "PubSubStore"))).ToArray())
            {
                services.Remove(descriptor);
            }
            silo.AddAzureBlobJournalStorage(options =>
            {
                options.ContainerName = $"{IntoChatOSNames.GrainStateContainer}-wal";
                options.BlobServiceClient = account.Blobs();
            });
            silo.AddAzureQueueStreams(BrainStorageHosting.StreamProviderName, optionsBuilder =>
            {
                optionsBuilder.Configure(aq => aq.QueueServiceClient = account.Queues());
            });
            silo.AddAzureBlobGrainStorage("PubSubStore", options => options.Configure<IOptions<OrleansOptions>>((o, module) =>
            {
                o.BlobServiceClient = account.Blobs();
                o.ContainerName = $"{module.Value.GrainStateContainer}-pubsub";
            }));
        }
    }

    private sealed class AzuriteJournalingPreConfigured;

    private sealed class ServicesSiloBuilder(IServiceCollection services, IConfiguration? configuration) : ISiloBuilder
    {
        public IServiceCollection Services { get; } = services;
        public IConfiguration Configuration { get; } = configuration ?? new ConfigurationBuilder().Build();
    }
}
