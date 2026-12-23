using IntoChat.Software;

namespace IntoChat.Aspire.Hosting;

public static class DevContainerOrchestratorHosting
{
    public static readonly SoftwareId SoftwareId = new("hanzhad", "devcontainers");

    public static SoftwareDescriptor DefaultDescriptor { get; } = new(SoftwareId, "1.2.0")
    {
        Title = "DevContainers Warm Slot Pool",
        Isolation = SoftwareIsolation.HostTrusted,
        OciImage = "ghcr.io/hanzhad/agent-devcontainers-orchestrator:v1.2.0",
        Hosting = new SoftwareHosting(
            ResourceName: "devcontainer-orchestrator",
            IconName: "BoxMultiple",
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
    };

    public static IResourceBuilder<ContainerResource> AddDevContainerOrchestrator(this IDistributedApplicationBuilder builder)
        => builder.TryAddSoftwareContainerFromCatalog(SoftwareId)
            ?? builder.AddSoftwareContainer(DefaultDescriptor);
}
