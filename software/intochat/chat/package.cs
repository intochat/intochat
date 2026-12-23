namespace IntoChat.Software.IntoChat.Chat;

[SoftwarePackage("intochat", "chat", "1.0.0")]
public sealed class ChatPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "chat"), "1.0.0")
    {
        Title = "IntoChat Chat",
        Description = "Primary conversation threads, message history, and chat workspace portal.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "chat",
            OptionsSection: "IntoChatOS:Modules:chat:Options"),
        ProvidesNeuronAliases = ["IConversation", "IChat"],
    };
}
