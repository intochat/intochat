using System.Reflection;
using DigitalBrain.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Qdrant;

[Module(ManifestName)]
public sealed class QdrantModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "qdrant";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IQdrant).Assembly;

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddLogging();
        services.TryAddSingleton<QdrantStore>(sp => new QdrantStore(
            sp.GetService<IConfiguration>() ?? configuration,
            logger: sp.GetRequiredService<ILogger<QdrantStore>>()));
        services.TryAddSingleton<IQdrant>(static sp => sp.GetRequiredService<QdrantStore>());
        services.AddHealthChecks().AddCheck<QdrantHealthCheck>("qdrant", tags: ["ready"]);
    }
}
