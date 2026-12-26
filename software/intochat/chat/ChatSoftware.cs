using IntoChat.Capabilities;
using IntoChat.Chat.Internal;
using IntoChat.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Chat;

public sealed class ChatOptions
{
    public string DefaultAgentHandle { get; set; } = "ino";
    public int MaxRecentMessages { get; set; } = 100;
    public bool EnableE2eeRooms { get; set; } = true;
}

internal sealed class ChatOptionsValidator : IValidateOptions<ChatOptions>
{
    public ValidateOptionsResult Validate(string? name, ChatOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DefaultAgentHandle))
        {
            return ValidateOptionsResult.Fail("DefaultAgentHandle must not be empty.");
        }

        if (options.MaxRecentMessages is < 10 or > 10_000)
        {
            return ValidateOptionsResult.Fail("MaxRecentMessages must be between 10 and 10000.");
        }

        return ValidateOptionsResult.Success;
    }
}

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
        NeuronTypes = [typeof(ChatHistory), typeof(Conversation)],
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

        services.TryAddEnumerable(ServiceDescriptor.Singleton<ISettingsContributor, ChatSettingsContributor>());
    }
}
