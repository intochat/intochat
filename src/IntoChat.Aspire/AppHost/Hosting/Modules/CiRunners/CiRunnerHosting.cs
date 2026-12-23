using IntoChat.Aspire.Hosting;
using IntoChat.Modules.Configuration;
using IntoChat.Software;

namespace IntoChat.CiRunners.Hosting;

public static class CiRunnerHosting
{
    public static readonly SoftwareId SoftwareId = new("hanzhad", "ci-runners");

    public static SoftwareDescriptor DefaultDescriptor { get; } = new(SoftwareId, "1.1.0")
    {
        Title = "CI Runners",
        Isolation = SoftwareIsolation.DevContainer,
        OciImage = "ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator:v1.1.0",
        Hosting = new SoftwareHosting(
            ResourceName: "ci-runners",
            IconName: "PlayCircle",
            Arguments: ["daemon", "--addr", "0.0.0.0:47291"],
            Endpoints: [new("http", TargetPort: 47291, HostPort: 47291)],
            Volumes:
            [
                new("intochat-ci-runners-cache", "/var/cache/ci-runners"),
                new("intochat-ci-runners-state", "/var/lib/ci-runners"),
            ],
            BindMounts: [new("/var/run/docker.sock", "/var/run/docker.sock")],
            Environment: new Dictionary<string, string>
            {
                ["CI_RUNNERS_SOCKET"] = CiRunnerControlClient.DefaultSocketPath,
                ["CI_RUNNERS_MEMORY_FLOOR_MIB"] = "4096",
                ["CI_RUNNER_IMAGE"] = "ghcr.io/hanzhad/self-hosted-ci-runners/runner:v1.1.0",
                ["CI_ORCHESTRATOR_IMAGE"] = "ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator:v1.1.0",
            },
            ContainerRuntimeArgs: ["--tmpfs", "/run/ci-runners:rw,noexec,nosuid,nodev,mode=0755,uid=65532,gid=65532"],
            ExplicitStart: true),
    };

    public static IResourceBuilder<ContainerResource> AddSelfHostedCiRunners(this IDistributedApplicationBuilder builder)
        => builder.TryAddSoftwareContainerFromCatalog(SoftwareId)
            ?? builder.AddSoftwareContainer(DefaultDescriptor);
}

public sealed class CiRunnerModuleHosting : ModuleHosting<IntoChat.Provisioning.ProvisioningModule>
{
    public override IntoChat.Modules.Options.ModuleId Module { get; } = new(CiRunnersModule.ManifestName);

    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var section = ModuleConfiguration.ModuleOptionsSection(CiRunnersModule.ManifestName);
        if (brain.ApplicationBuilder.Configuration[$"{section}:HttpEndpoint"] is { Length: > 0 } endpoint)
        {
            brain.AddProjection(new Variable(ModuleConfiguration.EnvironmentName($"{section}:HttpEndpoint"), endpoint));
        }
    }

    private sealed class Variable(string name, string value) : IntoChatOSModuleProjection
    {
        public override void Apply<TResource>(IResourceBuilder<TResource> builder)
            => ResourceBuilderExtensions.WithEnvironment(builder, name, value);
    }
}
