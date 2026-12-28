using IntoChat.Capabilities;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Sdk.Settings;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Software.FoundryLocal.Internal;

namespace Microsoft.Software.FoundryLocal;

[SoftwarePackage("microsoft", ManifestName, "1.0.0")]
public sealed class FoundryLocalSoftware : ISoftware<FoundryLocalOptions, FoundryLocalOptionsValidator>
{
    public const string ManifestName = "foundry-local";

    public static readonly SoftwareId PackageId = new("microsoft", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Microsoft Foundry Local (Copilot+ NPU)",
        Description = "Windows Copilot+ NPU accelerator exposing MEAI IChatClient for Phi-4-mini (MIT) on battery without waking the dGPU.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(FoundryLocalSoftware),
        ConfigureServicesAction = ConfigureServices,
        Provides = [new CapabilityId("foundry-local", 1)],
        ProvidedCapabilities = ["ai.runtime.foundry-local", "ai.accelerator.npu"],
    };

    public static void BindOptions(FoundryLocalOptions options, IConfigurationSection section)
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
        services.TryAddSingleton<IValidateOptions<FoundryLocalOptions>, FoundryLocalOptionsValidator>();
        services.AddOptions<FoundryLocalOptions>()
            .Configure(opts =>
            {
                if (optionsSection.Exists())
                {
                    BindOptions(opts, optionsSection);
                }
            });

        services.TryAddSingleton<IFoundryLocalBackend, FoundryLocalSdkBackend>();
        services.TryAddSingleton<FoundryLocalClientFactory>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IRuntimeAccelerator, FoundryLocalClientFactory>(
            static sp => sp.GetRequiredService<FoundryLocalClientFactory>()));
        services.TryAddKeyedSingleton<Func<ModelId, IChatClient>>(
            RuntimeId.FoundryLocal.Value,
            static (sp, _) => sp.GetRequiredService<FoundryLocalClientFactory>().CreateChatClient);
        services.AddSingleton(
            static sp => Tuple.Create<RuntimeId, Func<ModelId, IChatClient>>(
                RuntimeId.FoundryLocal,
                sp.GetRequiredService<FoundryLocalClientFactory>().CreateChatClient));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, FoundryLocalSettingsContributor>());
    }
}
