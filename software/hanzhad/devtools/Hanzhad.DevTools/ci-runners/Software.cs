using IntoChat.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hanzhad.DevTools;

[SoftwarePackage("hanzhad", "ci-runners", "1.1.0")]
public sealed class CiRunnersPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("hanzhad", "ci-runners");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.1.0")
    {
        Title = "CI Runners",
        Description = "Confined test and release verification runner for isolated workspace builds.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(CiRunnersPackage),
        ConfigureServicesAction = ConfigureServices,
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
                ["CI_RUNNERS_SOCKET"] = "/run/ci-runners/api.sock",
                ["CI_RUNNERS_MEMORY_FLOOR_MIB"] = "4096",
                ["CI_RUNNER_IMAGE"] = "ghcr.io/hanzhad/self-hosted-ci-runners/runner:v1.1.0",
                ["CI_ORCHESTRATOR_IMAGE"] = "ghcr.io/hanzhad/self-hosted-ci-runners/orchestrator:v1.1.0",
            },
            ContainerRuntimeArgs: ["--tmpfs", "/run/ci-runners:rw,noexec,nosuid,nodev,mode=0755,uid=65532,gid=65532"],
            ExplicitStart: true),
        Binaries =
        [
            SoftwareBinary.ForRid("win-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-windows-arm64.exe", "bc9459328b887b7673e379a4a49b2e9812d5198b3fa3f3eadc23644402e20e86", "ci-runners.exe"),
            SoftwareBinary.ForRid("osx-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-darwin-arm64", "07bfd8f8d618797fe88050898e3db4c58265f52df7975c1a12c561e1508be5ad", "ci-runners"),
            SoftwareBinary.ForRid("linux-x64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-linux-amd64", "191aab7cda441238f476141728d350e5c840b118858268b1faa265e5fb92c368", "ci-runners"),
            SoftwareBinary.ForRid("linux-arm64", "https://github.com/hanzhad/self-hosted-ci-runners/releases/download/v1.1.0/ci-runners-linux-arm64", "bdd079a86e8166e809ecc1636744ccdbc4eda27823e04af9c0a8b2aed9e614d5", "ci-runners"),
        ],
        Requires = [new SoftwareId("hanzhad", "devcontainers")],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSoftwareHttpClient(CiRunnerControlClient.HttpClientName, EgressPolicy.LoopbackAllowed);
    }
}
