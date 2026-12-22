using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Cli;

public static class CliHosting
{
    public const string ManifestName = "cli";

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
