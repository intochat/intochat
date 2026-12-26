using Hanzhad.Software.DevTools.Contracts;
using Hanzhad.Software.DevTools.Internal;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Secrets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hanzhad.Software.DevTools;

[SoftwarePackage("hanzhad", "devtools", "1.0.0")]
public sealed class DevToolsSoftware : ISoftware<DevToolsOptions, DevToolsOptionsValidator>
{
    public static readonly SoftwareId PackageId = new("hanzhad", "devtools");

    public static SoftwareDescriptor Descriptor { get; } = new(PackageId, "1.0.0")
    {
        Title = "Hanzhad DevTools",
        Description = "Hanzhad DevTools: warm-pool DevContainer confinement and CI runner pool over SecretHeaderBinding.",
        Isolation = SoftwareIsolation.HostTrusted,
        AllowOsNativeFallback = true,
        SoftwareType = typeof(DevToolsSoftware),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(DevToolsOptions).Assembly,
        ProvidedCapabilities = ["devtools.devcontainer@1", "devtools.ci-runners@1"],
        AllowedEgressSniHosts = ["localhost", "127.0.0.1"],
        Secrets =
        [
            new SecretDeclaration(
                "devtools.ci_runners.api_key",
                "CI Runners API Key",
                AllowedSniHosts: ["localhost", "127.0.0.1"]),
        ],
    };

    public static void BindOptions(DevToolsOptions options, IConfigurationSection section)
        => section.Bind(options);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddSingleton(Descriptor);
        services.AddSoftwareHttpClient<CiRunnerHttpClient>(
            PackageId,
            EgressPolicy.Public,
            auth: SecretHeaderBinding.Bearer("devtools.ci_runners.api_key"),
            resilience: HttpResilienceProfile.Standard,
            configure: static c => c.BaseAddress = new Uri("http://localhost:8090/"));
    }
}
