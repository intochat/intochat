using System.Reflection;
using DigitalBrain.Modules;
using DigitalBrain.Runtime.Orleans;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.RelateDb;

[DigitalBrain.Modules.Module(ManifestName)]
public sealed class RelateDbModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "relate";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IRelateGraph).Assembly;

    // One store per brain under that brain's home folder (in memory when the host names no home), and the host graph the
    // Studio reaches: the stamped caller's own brain.
    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var runtime = RuntimeOptions.Resolve(services);
        services.TryAddSingleton<IRelateGraphs>(sp =>
        {
            var config = sp.GetService<IConfiguration>() ?? configuration;
            var options = sp.GetService<RuntimeOptions>() ?? runtime;
            return new RelateGraphs(string.IsNullOrWhiteSpace(config[options.HomeKey])
                ? null
                : new BrainWorkspaceRoots(StateHome.Resolve(config, options).Path, Path.GetTempPath()));
        });
        services.TryAddSingleton<IRelateGraph, CallerRelateGraph>();
    }
}
