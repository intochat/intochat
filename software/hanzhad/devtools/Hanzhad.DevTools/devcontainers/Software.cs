using IntoChat.Software;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hanzhad.DevTools;

[SoftwarePackage("hanzhad", "devcontainers", "1.2.0")]
public sealed class DevContainersPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("hanzhad", "devcontainers"), "1.2.0")
    {
        Title = "DevContainers Warm Slot Pool",
        Description = "OCI devcontainer warm slot pool for confined multi-branch coding and sandboxed tool execution.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = false,
        OciImage = "ghcr.io/hanzhad/agent-devcontainers-orchestrator:v1.2.0",
        ConfigureServicesAction = ConfigureServices,
        Hosting = new SoftwareHosting(
            ResourceName: "devcontainer-orchestrator",
            IconName: "BoxMultiple",
            OptionsSection: SoftwareConfiguration.Section("hanzhad", "devcontainers"),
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

    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IDevContainerOrchestratorClient, WarmPoolDevContainerOrchestrator>();
    }
}
