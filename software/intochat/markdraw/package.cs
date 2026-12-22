using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Markdraw;

[SoftwarePackage("intochat", "markdraw", "1.0.0")]
public sealed class MarkdrawPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "markdraw"), "1.0.0")
    {
        Title = "IntoChat Markdraw",
        Description = "Declarative IntoChat.UI diagramming studio built on IMarkdrawCanvas.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IMarkdrawApp"],
        Scripts = ["scripts/markdraw-app.cs"],
    };
}
