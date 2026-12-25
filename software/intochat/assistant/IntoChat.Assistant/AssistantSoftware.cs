using IntoChat.Capabilities;
using IntoChat.AI.Agents;
using IntoChat.AI.Agents.Tools;
using IntoChat.AI.Models;
using IntoChat.Devices.Runtimes.SherpaOnnx;
using IntoChat.Settings;
using IntoChat.Tools;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Assistant;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class AssistantSoftware : ISoftware<AssistantOptions, AssistantOptionsValidator>
{
    public const string ManifestName = "assistant";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Assistant",
        Description = "Built-in IntoChat assistant persona, streaming Turn Engine, and MCP/contract tool runtime consuming Chat, Memory, Knowledge, and Behaviors strictly via *.Contracts.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(AssistantSoftware),
        NeuronTypes = [typeof(Assistant), typeof(ToolApprovalPolicy), typeof(Work.Orchestrator), typeof(Work.Work)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IAgentAsk).Assembly,
        Provides = [new CapabilityId("assistant", 1)],
        ProvidedCapabilities = ["assistant", "ai.turn-engine"],
        RequiredCapabilities = ["chat", "memory", "knowledge", "behaviors"],
        Requires =
        [
            new SoftwareId("intochat", "chat"),
            new SoftwareId("intochat", "memory"),
            new SoftwareId("intochat", "knowledge"),
            new SoftwareId("intochat", "shell-apps"),
        ],
    };

    public static void BindOptions(AssistantOptions options, IConfigurationSection section)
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
        services.Configure<IntoChat.Devices.DevicesOptions>(
            configuration.GetSection($"{SoftwareConfiguration.Section(PackageId)}:Devices"));
        services.TryAddSingleton<CliToolDiscovery>();
        services.TryAddSingleton<ICliProcessRunner, SystemCliProcessRunner>();
        services.TryAddSingleton<ICredentialResolver, VaultCredentialResolver>();
        services.TryAddSingleton<ModelClientFactory>();
        services.TryAddSingleton<IModelRoleClients, ModelRoleClients>();
        services.TryAddSingleton<CognitiveTurnPreflight>();
        services.TryAddSingleton<CapabilityGapAdvisor>();
        services.TryAddSingleton<Work.EgmHarness>();
        services.TryAddSingleton<AssistantTurnPipeline>();
        services.TryAddSingleton<IToolExecutionGate, ToolExecutionGate>();
        services.TryAddSingleton<ISherpaVoiceEngine, NativeSherpaVoiceEngine>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, AssistantSettingsContributor>());
    }
}
