using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Modules.Configuration;
using DigitalBrain.Modules.Options;
using IntoChat.OS.Aspire.Hosting;
using Microsoft.Extensions.Configuration;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Cluster;

namespace IntoChat.OS.Modules.Microsoft.Orleans;

public sealed class OrleansModuleHosting : IIntoChatOSModuleHosting
{
    public ModuleId Module { get; } = new(OrleansIntegrationNames.Id);

    private static readonly string GrainStateContainerKey =
        $"{ModuleConfiguration.ModuleOptionsSection("orleans")}:{nameof(OrleansOptions.GrainStateContainer)}";

    public void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var configuration = brain.GetModuleConfiguration("orleans");
        var options = configuration.GetModuleOptions<OrleansOptions>("orleans");
        // One source for the silo: the orleans module option. A deployment that did not choose one
        // explicitly carries its identity's container (a revision runs in its own copy).
        if (!HostConfiguration.IsModuleOptionSet(configuration, "orleans", nameof(OrleansOptions.GrainStateContainer)))
        { brain.AddProjection(new GrainStateContainer(brain.GrainStateContainer)); }
        if (!options.Azurite.Enabled) { return; }

        ProvisionAzurite(brain, options.Azurite);
    }

    internal static void ProvisionAzurite(IntoChatOSBuilder brain, AzuriteOptions azurite)
    {
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(azurite);
        if (brain.Storage is not null) { return; }

        var builder = brain.ApplicationBuilder;
        var persist = azurite.PersistentStorage;
        var isCloud = brain.Profile?.Cloud ?? true;
        var storage = builder.AddAzureStorage(brain.ResourceName(IntoChatOSNames.Storage))
            .RunAsEmulator(emulator =>
            {
                emulator.WithArgs("--silent");
                if (persist) { emulator.WithLifetime(ContainerLifetime.Persistent); }
                if (azurite.DataVolume is { } volume) { emulator.WithDataVolume(volume); }
                else if (persist) { emulator.WithDataVolume(LegacyNames.DataVolume(builder, LegacyNames.Resource(IntoChatOSNames.Storage))); }
            })
            .WithParentRelationship(brain.GetOrAddModuleNode(OrleansIntegrationNames.Id));
        var clustering = storage.AddTables(brain.ResourceName(IntoChatOSNames.Clustering));
        var reminders = storage.AddTables(brain.ResourceName(IntoChatOSNames.Reminders));
        var grainState = storage.AddBlobs(brain.ResourceName(IntoChatOSNames.GrainState));
        // The Aspire Orleans resource keeps development clustering: storage on it would project
        // Orleans__* provider keys into the silo, whose clustering the cloud topology configures instead.
        // Orleans clients find the tables through the builder's Clustering (WithReference(client)).
        brain.Storage = storage;
        brain.GrainState = grainState;
        brain.Clustering = clustering;
        brain.Reminders = reminders;
        brain.ClusteringResourceName = clustering.Resource.Name;
        foreach (var resource in new IResource[] { storage.Resource, clustering.Resource, reminders.Resource, grainState.Resource })
        { brain.RequireHealthyBeforeStart(resource); }
        var accountConnectionString = EmulatorAccountConnectionString(storage.Resource, grainState.Resource);
        if (isCloud)
        {
            // Azurite is the cloud topology's storage account: the silo runs Topology=cloud over it (03-12), and the emulator
            // connection string names its blob, queue and table endpoints. There is no Key Vault emulator, so a vault the AppHost
            // configuration names is passed through; without one the silo stops naming IntoChatOS:Cloud:KeyVault.
            brain.AddProjection(new CloudTopology(accountConnectionString, HostConfiguration.HostKey(builder.Configuration, IntoChatOSNames.CloudKeyVaultConfigurationKey)));
        }
        else
        {
            // Local/local+cloud run with Azurite emulator enabled: keep the local topology (so /relate/, local disk and local
            // checkout remain active) while projecting the Azurite storage account connection string for Azure Blob grain storage,
            // Azure Queue streams, and Azure Table reminders.
            brain.AddProjection(new LocalAzuriteStorage(accountConnectionString));
        }
    }

    // Aspire's per-service AzureBlobStorageResource.ConnectionStringExpression includes ONLY BlobEndpoint; passing that single
    // string as IntoChatOS:Cloud:Storage leaves QueueEndpoint and TableEndpoint unset, causing Azure.Data.Tables / Azure.Storage.Queues
    // to fall back to https://devstoreaccount1.table.core.windows.net (returning 403 AuthenticationFailed from live Azure!).
    // Compose all three emulator endpoints (Blob, Queue, Table) when storage.IsEmulator is true.
    internal static ReferenceExpression EmulatorAccountConnectionString(
        global::Aspire.Hosting.Azure.AzureStorageResource storage,
        IResourceWithConnectionString fallbackBlobAccount)
    {
        if (!storage.IsEmulator)
        {
            return fallbackBlobAccount.ConnectionStringExpression;
        }

        var blob = storage.GetEndpoint("blob");
        var queue = storage.GetEndpoint("queue");
        var table = storage.GetEndpoint("table");
        // Use 127.0.0.1 rather than EndpointProperty.Host ("localhost"): Azure.Storage.Blobs treats "localhost:<port>"
        // as virtual-hosted / product-style and drops the "/devstoreaccount1" account prefix unless the host is an IP literal!
        return ReferenceExpression.Create(
            $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint={blob.Property(EndpointProperty.Scheme)}://127.0.0.1:{blob.Property(EndpointProperty.Port)}/devstoreaccount1;QueueEndpoint={queue.Property(EndpointProperty.Scheme)}://127.0.0.1:{queue.Property(EndpointProperty.Port)}/devstoreaccount1;TableEndpoint={table.Property(EndpointProperty.Scheme)}://127.0.0.1:{table.Property(EndpointProperty.Port)}/devstoreaccount1;");
    }

    private sealed class GrainStateContainer(string container) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment(ModuleConfiguration.EnvironmentName(GrainStateContainerKey), container);
    }

    private sealed class LocalAzuriteStorage(ReferenceExpression accountConnectionString) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntoChatOSNames.CloudStorageConfigurationKey), accountConnectionString);
    }

    private sealed class CloudTopology(ReferenceExpression accountConnectionString, string? keyVault) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
        {
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntoChatOSNames.TopologyKey), IntoChatOSNames.TopologyCloud);
            builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntoChatOSNames.CloudStorageConfigurationKey), accountConnectionString);
            if (!string.IsNullOrWhiteSpace(keyVault))
            { builder.WithEnvironment(ModuleConfiguration.EnvironmentName(IntoChatOSNames.CloudKeyVaultConfigurationKey), keyVault); }
        }
    }
}
