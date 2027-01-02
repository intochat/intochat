using IntoChat.Capabilities;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nvidia.Software.Spark.Internal;

namespace Nvidia.Software.Spark;

[SoftwarePackage("nvidia", ManifestName, "1.0.0")]
public sealed class NvidiaSparkSoftware : ISoftware<NvidiaSparkOptions, NvidiaSparkOptionsValidator>
{
    public const string ManifestName = "spark";

    public static readonly SoftwareId PackageId = new("nvidia", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "NVIDIA DGX Spark Cluster",
        Description = "Zero-Python PGX/DGX Spark Anchor integration for vLLM TP=2+MTP, on-demand Muse Glimmer & FLUX.1-schnell, and native Concentus PersonaPlex 7B voice.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(NvidiaSparkSoftware),
        ConfigureServicesAction = ConfigureServices,
        Provides = [new CapabilityId("nvidia-spark", 1)],
        ProvidedCapabilities = ["ai.runtime.nvidia-spark", "ai.voice.personaplex-7b", "ai.image.flux-schnell"],
    };

    public static void BindOptions(NvidiaSparkOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SoftwareConfiguration.Section(PackageId));
        services.TryAddSingleton<IValidateOptions<NvidiaSparkOptions>, NvidiaSparkOptionsValidator>();
        services.AddOptions<NvidiaSparkOptions>()
            .Configure(opts =>
            {
                if (section.Exists())
                {
                    BindOptions(opts, section);
                }
            });

        services.AddHttpClient(NvidiaSparkClusterService.HttpClientName, static client =>
        {
            client.Timeout = TimeSpan.FromSeconds(300);
        });

        services.TryAddSingleton<NvidiaSparkMetrics>();
        services.TryAddSingleton<ISparkProcessRunner, SparkProcessRunner>();
        services.TryAddSingleton<ISparkNodeMemoryReader, SparkNodeMemoryReader>();
        services.TryAddSingleton<ISparkFileProbe, SparkFileProbe>();
        services.TryAddSingleton<ISparkDatagramPort, SparkDatagramPort>();
        services.TryAddSingleton<NvidiaSparkClusterService>();
        services.TryAddSingleton(static sp => new SparkClusterIdentity(
            sp.GetService<SovereignHome>() is { IsInMemory: false } home ? home.RootPath : null,
            sp.GetService<ILogger<SparkClusterIdentity>>()));
        services.TryAddSingleton<SparkStatusCache>();
        services.TryAddSingleton<NvidiaSparkPersonaPlexBridge>();
        services.TryAddSingleton<NvidiaSparkAccelerator>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeAccelerator, NvidiaSparkAccelerator>(
            static sp => sp.GetRequiredService<NvidiaSparkAccelerator>()));
        services.TryAddKeyedSingleton<Func<ModelId, IChatClient>>(
            RuntimeId.NvidiaSpark.Value,
            static (sp, _) => sp.GetRequiredService<NvidiaSparkAccelerator>().CreateChatClient);
        services.AddSingleton(
            static sp => Tuple.Create<RuntimeId, Func<ModelId, IChatClient>>(
                RuntimeId.NvidiaSpark,
                sp.GetRequiredService<NvidiaSparkAccelerator>().CreateChatClient));

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, NvidiaSparkSettingsContributor>());
        services.AddHostedService(static sp => sp.GetRequiredService<SparkStatusCache>());
        services.AddHostedService<NvidiaSparkDiscoveryResponder>();
        services.AddModuleEndpoints(NvidiaSparkEndpoints.MapEndpoints);
    }
}
