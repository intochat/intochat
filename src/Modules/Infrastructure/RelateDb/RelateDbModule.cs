using System.Reflection;
using Azure.Storage.Blobs;
using DigitalBrain.Modules;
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

        services.AddLogging();
        services.TryAddSingleton<IRelateGraphs>(sp => CreateGraphs(sp, configuration));
    }

    private static RelateGraphs CreateGraphs(IServiceProvider sp, IConfiguration fallbackConfig)
    {
        var config = sp.GetService<IConfiguration>() ?? fallbackConfig;
        var topology = config[IntoChatOSNames.TopologyKey];
        var isSovereign = IntoChatOSNames.IsSovereignTopology(topology);
        var isCloud = !IntoChatOSNames.UsesLocalModuleDefaults(topology);
        var checkpoints = sp.GetKeyedService<BlobServiceClient>(IntoChatOSNames.GrainState)?.GetBlobContainerClient(RelateGraphs.CheckpointContainerName);
        var logger = sp.GetRequiredService<ILogger<RelateGraphService>>();

        if (isSovereign) { return CreateSovereignGraphs(config, checkpoints, logger); }

        var (homePath, isInMemory) = ResolveHome(config[IntoChatOSNames.HomeKey]);
        var roots = isCloud
            ? new BrainWorkspaceRoots(Path.Combine(Path.GetTempPath(), "intochat-relate-ssd"), Path.GetTempPath())
            : (homePath is null || isInMemory ? null : new BrainWorkspaceRoots(homePath, Path.GetTempPath()));
        return new RelateGraphs(roots, checkpoints, logger, isSovereignTopology: false);
    }

    private static RelateGraphs CreateSovereignGraphs(
        IConfiguration config, BlobContainerClient? checkpoints, ILogger<RelateGraphService> logger)
    {
        var rawHome = config[IntoChatOSNames.HomeKey];
        if (string.IsNullOrWhiteSpace(rawHome))
        {
            throw new InvalidOperationException("Sovereign OS requires an explicit encrypted IntoChatOS:Home path for RelateDB (Path.GetTempPath() fallback is forbidden).");
        }
        var (homePath, isInMemory) = ResolveHome(rawHome);
        var bootMode = SovereignBootModes.TryParse(config[IntoChatOSNames.BootModeKey], out var parsedMode) ? parsedMode : SovereignBootMode.Installed;
        if (isInMemory || homePath is null) { return new RelateGraphs(null, checkpoints, logger, isSovereignTopology: false); }
        StorageEncryptionVerifier.AssertLiveSystemEncryptedStateMount(homePath, bootMode);
        return new RelateGraphs(new BrainWorkspaceRoots(homePath, Path.Combine(homePath, "run")), checkpoints, logger, isSovereignTopology: true);
    }

    private static (string? Path, bool IsInMemory) ResolveHome(string? rawHome)
    {
        var trimmed = rawHome?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) { return (null, false); }
        if (string.Equals(trimmed, "memory", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return (null, true);
        }
        return (System.IO.Path.GetFullPath(trimmed), false);
    }
}
