using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Cli;

[Module(ManifestName)]
public sealed class CliModule : Module
{
    internal const string ManifestName = "cli";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static System.Reflection.Assembly? Contracts { get; } = typeof(ICli).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.TryAddSingleton<ICliExecutor, HostProcessCliExecutor>();
        services.TryAddSingleton<IAntigravityStreamPool>(sp =>
        {
            var pool = new AntigravityStreamPool(sp.GetService<TimeProvider>(), sp.GetService<ILogger<AntigravityStreamPool>>());
            pool.PreWarmStandby();
            return pool;
        });
        services.TryAddSingleton<IExternalAgent, AntigravityAgent>();
    }
}
