namespace IntoChat.Software.IntoChat.Spaces;

[SoftwarePackage("intochat", "spaces", "1.0.0")]
public sealed class SpacesPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "spaces"), "1.0.0")
    {
        Title = "IntoChat Spaces",
        Description = "Group spaces, shared conversation threads, and member presence signals.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["ISpace"],
        Requires = [new SoftwareId("intochat", "chat")],
        Scripts = ["scripts/spaces.cs"],
    };
}
