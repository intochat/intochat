using IntoChat.Capabilities;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices.Voice;
using IntoChat.Sdk.AI.Voice;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Software.Perception.Contracts;
using IntoChat.Software.Perception.Internal;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Perception;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class PerceptionSoftware : ISoftware<PerceptionOptions, PerceptionOptionsValidator>
{
    public const string ManifestName = "perception";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Perception",
        Description = "In-process CPU/NPU ONNX and Sherpa-ONNX perception (Silero VAD, Moonshine, Parakeet, Kokoro-82M non-GPL G2P, Snowflake-Arctic-Embed-m-v2.0) with 0 MB GPU VRAM.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(PerceptionSoftware),
        NeuronTypes = [],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IModelFabric).Assembly,
        Provides = [new CapabilityId("perception", 1)],
        ProvidedCapabilities = ["ai.perception", "ai.hear", "ai.speak", "ai.talk", "ai.embed"],
    };

    public static void BindOptions(PerceptionOptions options, IConfigurationSection section)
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
        services.TryAddSingleton<IValidateOptions<PerceptionOptions>, PerceptionOptionsValidator>();
        services.AddOptions<PerceptionOptions>()
            .Configure(opts =>
            {
                if (optionsSection.Exists())
                {
                    BindOptions(opts, optionsSection);
                }
            });

        services.TryAddSingleton<ArcticEmbedOnnxProvider>();
        services.TryAddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(static sp => sp.GetRequiredService<ArcticEmbedOnnxProvider>());

        services.TryAddSingleton<SileroVadDetector>();
        services.TryAddSingleton<IVoiceActivityDetector>(static sp => sp.GetRequiredService<SileroVadDetector>());

        services.TryAddSingleton<MoonshineSttProvider>();
        services.TryAddSingleton<ParakeetSherpaSttProvider>();
        services.TryAddSingleton<CompositeOnnxSttClient>();
        services.TryAddSingleton<ISpeechToTextClient>(static sp => sp.GetRequiredService<CompositeOnnxSttClient>());

        services.TryAddSingleton<KokoroSherpaTtsProvider>();
        services.TryAddSingleton<ITextToSpeechClient>(static sp => sp.GetRequiredService<KokoroSherpaTtsProvider>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddEgressClient(PersonaPlexVoiceBackend.HttpClientName, EgressPolicy.PrivateNetworkAllowed);

        services.TryAddSingleton<OwnerVoicePreemptionTracker>();
        services.TryAddSingleton<IOwnerVoicePreemptionHook>(static sp => sp.GetRequiredService<OwnerVoicePreemptionTracker>());

        services.TryAddSingleton<CascadedTalkPipeline>();
        services.TryAddSingleton<PersonaPlexVoiceBackend>();
        services.TryAddSingleton<IPerceptionPort, PerceptionPort>();
    }
}
