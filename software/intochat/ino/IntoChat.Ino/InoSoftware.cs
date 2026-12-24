using IntoChat.Capabilities;
using IntoChat.Modules.AI.Agents;
using IntoChat.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Ino;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class InoSoftware : ISoftware<InoOptions, InoOptionsValidator>
{
    public const string ManifestName = "ino";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Ino Assistant",
        Description = "Built-in IntoChat assistant persona, Turn Engine, and LLM turn middleware consuming Chat, Memory, Knowledge, and Behaviors strictly via *.Contracts.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(InoSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAgentAsk).Assembly,
        Provides = [new CapabilityId("assistant", 1)],
        ProvidedCapabilities = ["assistant.ino", "ai.turn-engine"],
        RequiredCapabilities = ["chat", "memory", "knowledge", "behaviors"],
        Requires =
        [
            new SoftwareId("intochat", "chat"),
            new SoftwareId("intochat", "memory"),
            new SoftwareId("intochat", "knowledge"),
            new SoftwareId("intochat", "shell-apps"),
        ],
    };

    public static void BindOptions(InoOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton(TimeProvider.System);
        services.Configure<IntoChat.Modules.Devices.DevicesOptions>(
            configuration.GetSection($"{SoftwareConfiguration.Section(PackageId)}:Devices"));
        services.TryAddSingleton<CognitiveTurnPreflight>();
        services.TryAddSingleton<CapabilityGapAdvisor>();
        services.TryAddSingleton<ResonanceTurnPipeline>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, InoSettingsContributor>());
    }
}
