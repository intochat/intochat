using IntoChat.Chat;
using IntoChat.Invocation;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.IntoChat.Chat;

[SoftwarePackage("intochat", "chat", "1.0.0")]
public sealed class ChatPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("intochat", "chat");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(ChatPackage),
        ContractsAssembly = typeof(ChatPackage).Assembly,
        ConfigureServicesAction = ConfigureServices,
        Title = "IntoChat Chat",
        Description = "Flagship signal-driven conversation threads, @Ino sessions, E2EE cross-brain DMs & rooms, and declarative ChatScreen.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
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
        Screens =
        [
            new(
                typeof(ChatScreen),
                "app.chat",
                ChatDefaults.AppName,
                "Chat",
                "Chat with @Ino, friends, DMs, encrypted rooms, and voice/video calls.",
                "message-square",
                "Social",
                1,
                0,
                false,
                static () => ChatScreen.Bundle),
        ],
        Hosting = new SoftwareHosting(
            ResourceName: "chat",
            OptionsSection: "IntoChatOS:Modules:chat:Options"),
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = configuration;
        RuntimeProtocol.Register(ChatJsonContext.Default);
    }
}
