using IntoChat.Software.Chat.Contracts;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Settings;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Software.Chat.Internal;
using IntoChat.Sdk.Settings.Notifications;
using IntoChat.Software.Chat.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Software.Chat;

[SoftwarePackage("intochat", ManifestName, "1.0.0")]
public sealed class ChatSoftware : ISoftware<ChatOptions, ChatOptionsValidator>
{
    public const string ManifestName = "chat";

    public static readonly SoftwareId PackageId = new("intochat", ManifestName);

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "IntoChat Chat",
        Description = "Unified sovereign & shared messaging, chat history, live turn streaming, and interactive cards.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(ChatSoftware),
        NeuronTypes = [typeof(ChatHistory), typeof(Conversation), typeof(ChatScreen)],
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(IChatHistory).Assembly,
        Provides = [new CapabilityId("chat", 1)],
        ProvidedCapabilities = ["chat.history", "chat.conversation"],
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

        services.TryAddSingleton<IChatSearchIndex, ChatSearchIndex>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, ChatSettingsContributor>());
        ScreenPackageRegistry.Register(typeof(ChatScreen), static () => ChatScreen.Bundle);
    }
}
