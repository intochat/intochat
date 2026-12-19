using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Azure;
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
        var storage = AddEmulatorStorage(builder, brain, azurite);
        var clustering = storage.AddTables(brain.ResourceName(IntoChatOSNames.Clustering));
        var reminders = storage.AddTables(brain.ResourceName(IntoChatOSNames.Reminders));
        var grainState = storage.AddBlobs(brain.ResourceName(IntoChatOSNames.GrainState));
        brain.Storage = storage;
        brain.GrainState = grainState;
        brain.Clustering = clustering;
        brain.Reminders = reminders;
        brain.ClusteringResourceName = clustering.Resource.Name;
        foreach (var resource in new IResource[] { storage.Resource, clustering.Resource, reminders.Resource, grainState.Resource }) { brain.RequireHealthyBeforeStart(resource); }
        if (brain.Profile?.Cloud ?? true)
        {
            brain.AddProjection(new CloudTopology(EmulatorAccountConnectionString(storage.Resource, grainState.Resource), HostConfiguration.HostKey(builder.Configuration, IntoChatOSNames.CloudKeyVaultConfigurationKey)));
        }
    }

    private static IResourceBuilder<AzureStorageResource> AddEmulatorStorage(IDistributedApplicationBuilder builder, IntoChatOSBuilder brain, AzuriteOptions azurite)
        => builder.AddAzureStorage(brain.ResourceName(IntoChatOSNames.Storage))
            .RunAsEmulator(emulator =>
            {
                emulator.WithArgs("--silent");
                if (azurite.PersistentStorage) { emulator.WithLifetime(ContainerLifetime.Persistent); }
                if (azurite.DataVolume is { } volume) { emulator.WithDataVolume(volume); }
                else if (azurite.PersistentStorage) { emulator.WithDataVolume(ResourceNames.LegacyDataVolume(builder, ResourceNames.LegacyResource(IntoChatOSNames.Storage))); }
            })
            .WithParentRelationship(brain.GetOrAddModuleNode(OrleansIntegrationNames.Id));

    internal static ReferenceExpression EmulatorAccountConnectionString(
        AzureStorageResource storage,
        IResourceWithConnectionString fallbackBlobAccount)
    {
        if (!storage.IsEmulator)
        {
            return fallbackBlobAccount.ConnectionStringExpression;
        }

        var blob = storage.GetEndpoint("blob");
        var queue = storage.GetEndpoint("queue");
        var table = storage.GetEndpoint("table");
        return ReferenceExpression.Create(
            $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey=Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==;BlobEndpoint={blob.Property(EndpointProperty.Scheme)}://127.0.0.1:{blob.Property(EndpointProperty.Port)}/devstoreaccount1;QueueEndpoint={queue.Property(EndpointProperty.Scheme)}://127.0.0.1:{queue.Property(EndpointProperty.Port)}/devstoreaccount1;TableEndpoint={table.Property(EndpointProperty.Scheme)}://127.0.0.1:{table.Property(EndpointProperty.Port)}/devstoreaccount1;");
    }

    private sealed class GrainStateContainer(string container) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => builder.WithEnvironment(ModuleConfiguration.EnvironmentName(GrainStateContainerKey), container);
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
