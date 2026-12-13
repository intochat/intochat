using System.Reflection;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody;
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

    // Registered by default on local/local+cloud/sovereign topologies, and opt-in on cloud via IntoChatOS:Modules:relate:AllowInCloud=true
    // (RelateDB Studio /relate/ remains strictly local-only via RelateDashboard.MapsOn).
    // One store per brain under that brain's home folder (in memory when the host names no home; never Path.GetTempPath() on sovereign topology).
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
            var topology = config[IntoChatOSNames.TopologyKey];
            var isSovereign = IntoChatOSNames.IsSovereignTopology(topology);
            var isCloud = !IntoChatOSNames.UsesLocalModuleDefaults(topology);
            Azure.Storage.Blobs.BlobContainerClient? checkpoints = null;
            if (sp.GetKeyedService<Azure.Storage.Blobs.BlobServiceClient>(IntoChatOSNames.GrainState) is { } blobService)
            {
                checkpoints = blobService.GetBlobContainerClient(RelateGraphs.CheckpointContainerName);
            }

            if (isSovereign)
            {
                var rawHome = config[options.HomeKey];
                if (string.IsNullOrWhiteSpace(rawHome))
                {
                    throw new InvalidOperationException("Sovereign OS requires an explicit encrypted IntoChatOS:Home path for RelateDB (Path.GetTempPath() fallback is forbidden).");
                }

                var resolvedHome = StateHome.Resolve(config, options);
                var bootMode = KernelCmdlineParser.TryParseMode(config[IntoChatOSNames.BootModeKey], out var parsedMode)
                    ? parsedMode
                    : SovereignBootMode.Installed;
                if (resolvedHome.IsInMemory)
                {
                    return new RelateGraphs(null, checkpoints, sp.GetRequiredService<ILogger<RelateGraphService>>(), isSovereignTopology: false);
                }

                StorageEncryptionVerifier.AssertLiveSystemEncryptedStateMount(resolvedHome.Path, bootMode);

                var sovereignRoots = new BrainWorkspaceRoots(resolvedHome.Path, Path.Combine(resolvedHome.Path, "run"));
                return new RelateGraphs(sovereignRoots, checkpoints, sp.GetRequiredService<ILogger<RelateGraphService>>(), isSovereignTopology: true);
            }

            // On Cloud (or when Blob storage is bound without a local SSD workspace), put the mmap .rl file on fast container /tmp SSD
            // so RelateDB never mmaps over SMB/Azure Files while checkpointing durably to Blob Storage.
            var resolved = string.IsNullOrWhiteSpace(config[options.HomeKey]) ? null : StateHome.Resolve(config, options);
            var roots = isCloud
                ? new BrainWorkspaceRoots(Path.Combine(Path.GetTempPath(), "intochat-relate-ssd"), Path.GetTempPath())
                : (resolved is null || resolved.IsInMemory
                    ? null
                    : new BrainWorkspaceRoots(resolved.Path, Path.GetTempPath()));
            return new RelateGraphs(roots, checkpoints, sp.GetRequiredService<ILogger<RelateGraphService>>(), isSovereignTopology: false);
        });
    }
}
