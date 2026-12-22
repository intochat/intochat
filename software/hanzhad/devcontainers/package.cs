using IntoChat.Software;

namespace IntoChat.Software.Hanzhad.DevContainers;

[SoftwarePackage("hanzhad", "devcontainers", "1.2.0")]
public sealed class DevContainersPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("hanzhad", "devcontainers"), "1.2.0")
    {
        Title = "DevContainers Warm Slot Pool",
        Description = "OCI devcontainer warm slot pool for confined multi-branch coding and sandboxed tool execution.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        Binaries =
        [
            SoftwareBinary.ForRid("any", "https://github.com/hanzhad/agent-devcontainers-orchestrator/releases/download/v1.2.0/devcontainer-orchestrator.sh", "b29c6adb105f561baab124bc122081a8515be9347b028984a294b01c77a87840", "devcontainers/devcontainer-orchestrator.sh"),
        ],
        ProvidesNeuronAliases = ["IDevContainerPool"],
    };
}
