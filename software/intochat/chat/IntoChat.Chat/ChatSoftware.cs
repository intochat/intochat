using IntoChat.Chat.Contracts;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Chat;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class ChatSoftware : ISoftware<ChatOptions, ChatOptionsValidator>
{
    public const string ManifestName = "chat";
    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static string? LegacyModuleKey => "chat";

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(ChatSoftware),
        ContractsAssembly = typeof(IChatShelf).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat Chat",
        Description = "Signal-driven conversation threads, @Ino sessions, E2EE cross-brain rooms, and declarative ChatScreen.",
        ProvidedCapabilities = ["chat@1"],
        NeuronTypes =
        [
            typeof(ChatShelfNeuron),
            typeof(ConversationNeuron),
        ],
        TopologySeeds =
        [
            ChatTopologySeed.Shared,
        ],
    };

    public static void BindOptions(ChatOptions options, IConfigurationSection section)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(section);
        section.Bind(options);
    }

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, ChatSettingsContributor>());
        RuntimeProtocol.Register(ChatContractsJsonContext.Default);
        ChatNeuronProxies.EnsureRegistered();

        foreach (var descriptor in services)
        {
            if (descriptor.ImplementationInstance is DigitalBrain.Runtime.Orleans.Serialization.OrleansJsonRegistry registry)
            {
                registry
                    .AddResolver(ChatContractsJsonContext.Default)
                    .RegisterSignal<ChatMessageSent>()
                    .RegisterSignal<AgentTurnRequested>();
            }
        }
    }
}
