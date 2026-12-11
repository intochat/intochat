using System.Reflection;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.RelateDb;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class RelateDbModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "relate";
    internal const string AllowInCloudKey = "IntoChatOS:Modules:relate:AllowInCloud";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IRelateGraph).Assembly;

    // Registered by default on local/local+cloud topologies, and opt-in on cloud via IntoChatOS:Modules:relate:AllowInCloud=true
    // (RelateDB Studio /relate/ remains strictly local-only via RelateDashboard.MapsOn).
    // One store per brain under that brain's home folder (in memory when the host names no home).
    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var allowInCloud = string.Equals(configuration[AllowInCloudKey]?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        if (!IntoChatOSNames.UsesLocalModuleDefaults(configuration[IntoChatOSNames.TopologyKey]) && !allowInCloud) { return; }

        var runtime = RuntimeOptions.Resolve(services);
        services.AddLogging();
        services.TryAddSingleton<IRelateGraphs>(sp =>
        {
            var config = sp.GetService<IConfiguration>() ?? configuration;
            var options = sp.GetService<RuntimeOptions>() ?? runtime;
            var isCloud = !IntoChatOSNames.UsesLocalModuleDefaults(config[IntoChatOSNames.TopologyKey]);
            Azure.Storage.Blobs.BlobContainerClient? checkpoints = null;
            if (sp.GetKeyedService<Azure.Storage.Blobs.BlobServiceClient>(IntoChatOSNames.GrainState) is { } blobService)
            {
                checkpoints = blobService.GetBlobContainerClient(RelateGraphs.CheckpointContainerName);
            }

            // On Cloud (or when Blob storage is bound without a local SSD workspace), put the mmap .rl file on fast container /tmp SSD
            // so RelateDB never mmaps over SMB/Azure Files while checkpointing durably to Blob Storage.
            var roots = isCloud
                ? new BrainWorkspaceRoots(Path.Combine(Path.GetTempPath(), "intochat-relate-ssd"), Path.GetTempPath())
                : (string.IsNullOrWhiteSpace(config[options.HomeKey])
                    ? null
                    : new BrainWorkspaceRoots(StateHome.Resolve(config, options).Path, Path.GetTempPath()));
            return new RelateGraphs(roots, checkpoints, sp.GetRequiredService<ILogger<RelateGraphService>>());
        });
    }
}
