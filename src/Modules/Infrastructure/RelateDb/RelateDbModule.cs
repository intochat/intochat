using System.Reflection;
using Azure.Storage.Blobs;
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

[Module(ManifestName)]
public sealed class RelateDbModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "relate";
    internal const string AllowInCloudKey = "IntoChatOS:Modules:relate:AllowInCloud";

    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [], Settings: [], Secrets: []);

    public static Assembly? Contracts => typeof(IRelateGraph).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var allowInCloud = string.Equals(configuration[AllowInCloudKey]?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        if (!IntoChatOSNames.UsesLocalModuleDefaults(configuration[IntoChatOSNames.TopologyKey]) && !allowInCloud) { return; }

        var runtime = RuntimeOptions.Resolve(services);
        services.AddLogging();
        services.TryAddSingleton<IRelateGraphs>(sp => CreateGraphs(sp, configuration, runtime));
    }

    private static RelateGraphs CreateGraphs(IServiceProvider sp, IConfiguration fallbackConfig, RuntimeOptions fallbackOptions)
    {
        var config = sp.GetService<IConfiguration>() ?? fallbackConfig;
        var options = sp.GetService<RuntimeOptions>() ?? fallbackOptions;
        var topology = config[IntoChatOSNames.TopologyKey];
        var isSovereign = IntoChatOSNames.IsSovereignTopology(topology);
        var isCloud = !IntoChatOSNames.UsesLocalModuleDefaults(topology);
        var checkpoints = sp.GetKeyedService<BlobServiceClient>(IntoChatOSNames.GrainState)?.GetBlobContainerClient(RelateGraphs.CheckpointContainerName);
        var logger = sp.GetRequiredService<ILogger<RelateGraphService>>();

        if (isSovereign) { return CreateSovereignGraphs(config, options, checkpoints, logger); }

        var resolved = string.IsNullOrWhiteSpace(config[options.HomeKey]) ? null : StateHome.Resolve(config, options);
        var roots = isCloud
            ? new BrainWorkspaceRoots(Path.Combine(Path.GetTempPath(), "intochat-relate-ssd"), Path.GetTempPath())
            : (resolved is null || resolved.IsInMemory ? null : new BrainWorkspaceRoots(resolved.Path, Path.GetTempPath()));
        return new RelateGraphs(roots, checkpoints, logger, isSovereignTopology: false);
    }

    private static RelateGraphs CreateSovereignGraphs(
        IConfiguration config, RuntimeOptions options, BlobContainerClient? checkpoints, ILogger<RelateGraphService> logger)
    {
        var rawHome = config[options.HomeKey];
        if (string.IsNullOrWhiteSpace(rawHome))
        {
            throw new InvalidOperationException("Sovereign OS requires an explicit encrypted IntoChatOS:Home path for RelateDB (Path.GetTempPath() fallback is forbidden).");
        }
        var resolvedHome = StateHome.Resolve(config, options);
        var bootMode = SovereignBootModes.TryParse(config[IntoChatOSNames.BootModeKey], out var parsedMode) ? parsedMode : SovereignBootMode.Installed;
        if (resolvedHome.IsInMemory) { return new RelateGraphs(null, checkpoints, logger, isSovereignTopology: false); }
        StorageEncryptionVerifier.AssertLiveSystemEncryptedStateMount(resolvedHome.Path, bootMode);
        return new RelateGraphs(new BrainWorkspaceRoots(resolvedHome.Path, Path.Combine(resolvedHome.Path, "run")), checkpoints, logger, isSovereignTopology: true);
    }
}
