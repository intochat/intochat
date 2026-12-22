using IntoChat.Software;

namespace IntoChat.Software.IntoChat.Engineering;

[SoftwarePackage("intochat", "engineering", "1.0.0")]
public sealed class EngineeringPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("intochat", "engineering"), "1.0.0")
    {
        Title = "IntoChat Engineering",
        Description = "Reactive @brainstorm, @grill, and @plan engineering workflows with Codebase IntoChat.UI screen over IPassengerIde.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        ProvidesNeuronAliases = ["IEngineeringWorkflow"],
        Requires = [new SoftwareId("zaneris", "passenger")],
        Scripts = ["scripts/workflows.cs"],
    };
}
