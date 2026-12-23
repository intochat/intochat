using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Shell;

[SoftwarePackage("intochat", "shell", "1.0.0")]
public sealed class ShellPackage : ISoftware
{
    public static readonly SoftwareId SoftwareId = new("intochat", "shell");

    public static SoftwareDescriptor Descriptor { get; } = new(SoftwareId, "1.0.0")
    {
        Title = "IntoChat Shell",
        Description = "Primary desktop, web, and mobile UI client shell for IntoChat OS.",
        Isolation = SoftwareIsolation.HostTrusted,
        Hosting = new SoftwareHosting(
            ResourceName: "shell",
            OptionsSection: "IntoChatOS:Modules:shell:Options",
            Environment: new Dictionary<string, string>
            {
                ["INTOCHATOS_SHELL"] = "desk",
                ["INTOCHATOS_CHAT"] = "main",
            }),
    };
}
