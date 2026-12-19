using System.Reflection;
using DigitalBrain.Capabilities.Http;
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

[Module(ManifestName)]
public sealed class QdrantModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "qdrant";

    public static ModuleManifest Manifest { get; } = new(Provides: [], Requires: [], Needs: [], Settings: [], Secrets: []);

    public static Assembly? Contracts => typeof(IQdrant).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddLogging();
        _ = services.AddEgressClient(QdrantStore.HttpClientName, EgressPolicy.LoopbackAllowed)
            .ConfigureHttpClient(static client => client.Timeout = TimeSpan.FromSeconds(30));
        services.TryAddSingleton<QdrantStore>(sp => new QdrantStore(
            sp.GetRequiredService<ILogger<QdrantStore>>(),
            sp.GetService<IConfiguration>() ?? configuration,
            httpClientFactory: sp.GetService<IHttpClientFactory>()));
        services.TryAddSingleton<IQdrant>(static sp => sp.GetRequiredService<QdrantStore>());
        services.AddHealthChecks().AddCheck<QdrantHealthCheck>("qdrant", tags: ["ready"]);
    }
}
