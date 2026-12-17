using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.CiRunners.Hosting;

/// <summary>
/// Options for registering the <c>ghcr.io/hanzhad/self-hosted-ci-runners</c> on-demand Aspire resource.
/// </summary>
public sealed class CiRunnerContainerOptions
{
    public const string SectionName = "IntoChatOS:CiRunners";

    public string ResourceName { get; set; } = "ci-runners";
    public string Image { get; set; } = "ghcr.io/hanzhad/self-hosted-ci-runners";
    public string Tag { get; set; } = "latest";
    public string SocketPath { get; set; } = CiRunnerControlClient.DefaultSocketPath;
    public int HttpPort { get; set; } = 47291;
    public long MemoryFloorMiB { get; set; } = CiRunnerSchedulePolicy.DefaultMemoryFloorMiB;
}

/// <summary>
/// Registers <c>ghcr.io/hanzhad/self-hosted-ci-runners</c> with <c>.WithExplicitStart()</c> so normal
/// daily OS boot runs 0 containers and shares the single on-demand Moby/Kata OCI engine socket when started.
/// </summary>
public static class CiRunnerHosting
{
    public const string DefaultImage = "ghcr.io/hanzhad/self-hosted-ci-runners";
    public const string SocketPathEnvironmentVariable = "CI_RUNNERS_SOCKET";
    public const string MemoryFloorEnvironmentVariable = "CI_RUNNERS_MEMORY_FLOOR_MIB";

    public static IResourceBuilder<ContainerResource> AddSelfHostedCiRunners(
        this IDistributedApplicationBuilder builder,
        Action<CiRunnerContainerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = new CiRunnerContainerOptions();
        builder.Configuration.GetSection(CiRunnerContainerOptions.SectionName).Bind(options);
        configure?.Invoke(options);

        return builder
            .AddContainer(options.ResourceName, options.Image, options.Tag)
            .WithImagePullPolicy(ImagePullPolicy.Missing)
            .WithExplicitStart()
            .WithIconName("PlayCircle")
            .WithHttpEndpoint(port: options.HttpPort, targetPort: options.HttpPort, name: "http")
            .WithEnvironment(SocketPathEnvironmentVariable, options.SocketPath)
            .WithEnvironment(MemoryFloorEnvironmentVariable, options.MemoryFloorMiB.ToString(CultureInfo.InvariantCulture))
            .WithVolume("intochat-ci-runners-cache", "/var/cache/ci-runners")
            .WithVolume("intochat-ci-runners-state", "/var/lib/ci-runners")
            .WithBindMount("/var/run/docker.sock", "/var/run/docker.sock")
            .WithContainerRuntimeArgs("--tmpfs", "/run/ci-runners:mode=0700,uid=0,gid=0");
    }
}

public sealed class CiRunnerModuleHosting : ModuleHosting<CiRunnerModule>
{
    public override void Configure(IntoChatOSBuilder brain)
    {
        ArgumentNullException.ThrowIfNull(brain);
        var section = ModuleConfiguration.ModuleOptionsSection(CiRunnerModule.ManifestName);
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
