using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Options for registering the <c>agent-devcontainers-orchestrator</c> compartment runtime container.
/// </summary>
public sealed class DevContainerOrchestratorOptions
{
    public const string SectionName = "IntoChatOS:DevContainers";

    public string ResourceName { get; set; } = "devcontainer-orchestrator";
    public string Image { get; set; } = "ghcr.io/hanzhad/agent-devcontainers-orchestrator";
    public string Tag { get; set; } = "latest";
    public string SocketPath { get; set; } = "/run/devcontainer-orchestrator/orchestrator.sock";
    public string? PoolRamLimit { get; set; }
    public string? PoolCpuLimit { get; set; }
    public string CacheMaxGb { get; set; } = "10";
    public string BuildKitMaxGb { get; set; } = "20";
}

/// <summary>
/// Registers <c>ghcr.io/hanzhad/agent-devcontainers-orchestrator</c> with <c>.WithExplicitStart()</c>
/// so cold OS boot remains zero-Docker unless compartment slots are explicitly started.
/// </summary>
public static class DevContainerOrchestratorHosting
{
    public const string DefaultImage = "ghcr.io/hanzhad/agent-devcontainers-orchestrator";
    public const string DefaultSocketPath = "/run/devcontainer-orchestrator/orchestrator.sock";
    public const string SocketPathEnvironmentVariable = "DEVCONTAINER_ORCHESTRATOR_SOCKET";
    public const string PoolRamLimitEnvironmentVariable = "POOL_RAM_LIMIT";
    public const string PoolCpuLimitEnvironmentVariable = "POOL_CPU_LIMIT";
    public const string CacheMaxGbEnvironmentVariable = "CACHE_MAX_GB";
    public const string BuildKitMaxGbEnvironmentVariable = "BUILDKIT_MAX_GB";

    public static IResourceBuilder<ContainerResource> AddDevContainerOrchestrator(
        this IDistributedApplicationBuilder builder,
        Action<DevContainerOrchestratorOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new DevContainerOrchestratorOptions();
        builder.Configuration.GetSection(DevContainerOrchestratorOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        var poolRamLimit = !string.IsNullOrWhiteSpace(options.PoolRamLimit)
            ? options.PoolRamLimit
            : builder.Configuration[PoolRamLimitEnvironmentVariable] ?? string.Empty;
        var poolCpuLimit = !string.IsNullOrWhiteSpace(options.PoolCpuLimit)
            ? options.PoolCpuLimit
            : builder.Configuration[PoolCpuLimitEnvironmentVariable] ?? string.Empty;
        var cacheMaxGb = !string.IsNullOrWhiteSpace(options.CacheMaxGb)
            ? options.CacheMaxGb
            : builder.Configuration[CacheMaxGbEnvironmentVariable] ?? "10";
        var buildKitMaxGb = !string.IsNullOrWhiteSpace(options.BuildKitMaxGb)
            ? options.BuildKitMaxGb
            : builder.Configuration[BuildKitMaxGbEnvironmentVariable] ?? "20";
        var socketPath = !string.IsNullOrWhiteSpace(options.SocketPath)
            ? options.SocketPath
            : builder.Configuration[SocketPathEnvironmentVariable] ?? DefaultSocketPath;

        var container = builder
            .AddContainer(options.ResourceName, options.Image, options.Tag)
            .WithImagePullPolicy(ImagePullPolicy.Missing)
            .WithExplicitStart()
            .WithIconName("BoxMultiple")
            .WithEnvironment("PROJECTS_ROOT", "/projects")
            .WithEnvironment("STATE_DIR", "/state")
            .WithEnvironment(SocketPathEnvironmentVariable, socketPath)
            .WithEnvironment("DEVCONTAINER_ORCHESTRATOR_IMAGE", $"{options.Image}:{options.Tag}")
            .WithEnvironment(PoolRamLimitEnvironmentVariable, poolRamLimit)
            .WithEnvironment(PoolCpuLimitEnvironmentVariable, poolCpuLimit)
            .WithEnvironment(CacheMaxGbEnvironmentVariable, cacheMaxGb)
            .WithEnvironment(BuildKitMaxGbEnvironmentVariable, buildKitMaxGb)
            .WithVolume("intochat-devcontainers-projects", "/projects")
            .WithVolume("intochat-devcontainers-state", "/state")
            .WithBindMount("/var/run/docker.sock", "/var/run/docker.sock")
            .WithContainerRuntimeArgs("--tmpfs", "/run/devcontainer-orchestrator:mode=0700,uid=0,gid=0");

        if (OperatingSystem.IsLinux())
        {
            container.WithVolume("/sys/fs/cgroup", "/sys/fs/cgroup");
        }

        return container;
    }
}
