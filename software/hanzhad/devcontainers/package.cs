using IntoChat.Modules;

namespace IntoChat.Software.Hanzhad.DevContainers;

[SoftwarePackage("hanzhad", "devcontainers", "1.2.0")]
public sealed class DevContainersPackage : ISoftware<DevContainersOptions>
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("hanzhad", "devcontainers"), "1.2.0")
    {
        Title = "DevContainers Warm Slot Pool",
        Description = "OCI devcontainer warm slot pool for confined multi-branch coding and sandboxed tool execution.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = false,
        RequiresContainer = true,
        LoadsUnder = static topology => !string.Equals(topology, "cloud", StringComparison.OrdinalIgnoreCase),
        OciImage = "ghcr.io/hanzhad/agent-devcontainers-orchestrator:v1.2.0",
        Settings = [Setting.Of<DevContainersOptions>(DevContainersOptions.SectionName)],
        Hosting = new SoftwareHosting(
            ResourceName: "devcontainer-orchestrator",
            IconName: "BoxMultiple",
            OptionsSection: DevContainersOptions.SectionName,
            Volumes:
            [
                new("intochat-devcontainers-projects", "/projects"),
                new("intochat-devcontainers-state", "/state"),
            ],
            BindMounts: [new("/var/run/docker.sock", "/var/run/docker.sock")],
            Environment: new Dictionary<string, string>
            {
                ["PROJECTS_ROOT"] = "/projects",
                ["STATE_DIR"] = "/state",
                ["DEVCONTAINER_ORCHESTRATOR_SOCKET"] = "/run/devcontainer-orchestrator/orchestrator.sock",
                ["DEVCONTAINER_ORCHESTRATOR_IMAGE"] = "ghcr.io/hanzhad/agent-devcontainers-orchestrator:v1.2.0",
                ["CACHE_MAX_GB"] = "10",
                ["BUILDKIT_MAX_GB"] = "20",
            },
            ContainerRuntimeArgs: ["--tmpfs", "/run/devcontainer-orchestrator:mode=0700,uid=0,gid=0"],
            ExplicitStart: true,
            MountLinuxCgroup: true),
        Binaries =
        [
            SoftwareBinary.ForRid("any", "https://github.com/hanzhad/agent-devcontainers-orchestrator/releases/download/v1.2.0/devcontainer-orchestrator.sh", "b29c6adb105f561baab124bc122081a8515be9347b028984a294b01c77a87840", "devcontainers/devcontainer-orchestrator.sh"),
        ],
    };
}
