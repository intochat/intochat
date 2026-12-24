using Azure.Storage.Blobs;
using IntoChat.Host.Configuration;
using IntoChat.Modules.Infrastructure.Storage;
using IntoChat.Modules.RelateDb;
using IntoChat.Software;
using IntoChat.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.Relate;

[SoftwarePackage("relatedb", "relate", "1.0.0")]
public sealed class RelateSoftware : ISoftware
{
    public const string AllowInCloudKey = "IntoChatOS:Software:relatedb:relate:AllowInCloud";

    public static readonly SoftwareId PackageId = new("relatedb", "relate");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(RelateSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IRelateGraph).Assembly,
        Title = "RelateDB Property Graph",
        Description = "Idempotent IRelateGraph property graph engine for personal memory topology over FastCDC CIDs.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        ProvidedCapabilities = ["storage.graph"],
        Requires = [new SoftwareId("postgres", "postgres")],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var allowInCloud = string.Equals(configuration[AllowInCloudKey]?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
        if (IntoChatOSNames.UsesLocalModuleDefaults(configuration[IntoChatOSNames.TopologyKey]) || allowInCloud)
        {
            services.AddLogging();
            services.TryAddSingleton<IRelateGraphs>(sp => CreateGraphs(sp, configuration));
        }

        services.TryAddSingleton<IBrainGraphStore>(static sp =>
            sp.GetService<RelateDbBrainGraphStore>()
            ?? new RelateDbBrainGraphStore(sp.GetRequiredService<IRelateGraphs>(), fallback: null));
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
        if (isInMemory || homePath is null) { return new RelateGraphs(null, checkpoints, logger, isSovereignTopology: false); }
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
