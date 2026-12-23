namespace IntoChat.Software.IntoChat.Ino;

[SoftwarePackage("intochat", "ino", "1.0.0")]
public sealed class InoPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "ino"), "1.0.0")
    {
        Title = "Ino Assistant",
        Description = "Built-in IntoChat assistant persona, constitutional self-model, and default cognitive synapses.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Hosting = new SoftwareHosting(
            ResourceName: "ino",
            OptionsSection: "IntoChatOS:Modules:ino:Options"),
        ProvidesNeuronAliases = ["IIno", "IAssistant"],
        Requires =
        [
            new SoftwareId("intochat", "chat"),
            new SoftwareId("intochat", "memory"),
        ],
    };
}
