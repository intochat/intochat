using Apple.Software.Mlx.Internal;
using IntoChat.Capabilities;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Apple.Software.Mlx;

[SoftwarePackage("apple", ManifestName, "1.0.0")]
public sealed class AppleMlxSoftware : ISoftware<AppleMlxOptions, AppleMlxOptionsValidator>
{
    public const string ManifestName = "mlx";

    public static readonly SoftwareId PackageId = new("apple", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Apple Silicon MLX & Caramel-2 Voice",
        Description = "Zero-Python mlx-c sidecar accelerator on Apple Silicon (M1-M4, >=16 GB Unified Memory) exposing MEAI IChatClient and Caramel-2 48 kHz studio TTS.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(AppleMlxSoftware),
        ConfigureServicesAction = ConfigureServices,
        Provides = [new CapabilityId("apple-mlx", 1)],
        ProvidedCapabilities = ["ai.runtime.apple-mlx", "ai.voice.caramel2-48khz"],
    };

    public static void BindOptions(AppleMlxOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var optionsSection = configuration.GetSection(SoftwareConfiguration.Section(PackageId));
        services.TryAddSingleton<IValidateOptions<AppleMlxOptions>, AppleMlxOptionsValidator>();
        services.AddOptions<AppleMlxOptions>()
            .Configure(opts =>
            {
                if (optionsSection.Exists())
                {
                    BindOptions(opts, optionsSection);
                }
            });

        services.AddHttpClient(HttpMlxSidecarTransport.HttpClientName, static (sp, client) =>
        {
            var opts = sp.GetService<IOptions<AppleMlxOptions>>()?.Value ?? new AppleMlxOptions();
            client.BaseAddress = opts.SidecarEndpoint;
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.TryAddSingleton<IMlxSidecarTransport, HttpMlxSidecarTransport>();
        services.TryAddSingleton<AppleMlxClientFactory>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeAccelerator, AppleMlxClientFactory>(
            static sp => sp.GetRequiredService<AppleMlxClientFactory>()));
        services.TryAddKeyedSingleton<Func<ModelId, IChatClient>>(
            RuntimeId.AppleMlx.Value,
            static (sp, _) => sp.GetRequiredService<AppleMlxClientFactory>().CreateChatClient);
        services.AddSingleton(
            static sp => Tuple.Create<RuntimeId, Func<ModelId, IChatClient>>(
                RuntimeId.AppleMlx,
                sp.GetRequiredService<AppleMlxClientFactory>().CreateChatClient));

        services.TryAddSingleton<Caramel2MlxTtsSynthesizer>();
        services.TryAddKeyedSingleton<ITextToSpeechClient>(
            "caramel-2",
            static (sp, _) => sp.GetRequiredService<Caramel2MlxTtsSynthesizer>());
        services.TryAddKeyedSingleton<ITextToSpeechClient>(
            "caramel-2-mlx-48khz",
            static (sp, _) => sp.GetRequiredService<Caramel2MlxTtsSynthesizer>());

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, AppleMlxSettingsContributor>());
    }
}
