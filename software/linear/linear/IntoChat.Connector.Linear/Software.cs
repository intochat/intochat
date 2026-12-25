using IntoChat.Marketplace.Contracts;
using IntoChat.Modules.Linear.Screens;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Connector.Linear;

[SoftwarePackage("linear", "linear", "1.0.0")]
public sealed class LinearPackage : ISoftware
{
    public static SoftwareDescriptor Descriptor => new(new SoftwareId("linear", "linear"), "1.0.0")
    {
        SoftwareType = typeof(LinearPackage),
        ConfigureServicesAction = ConfigureServices,
        ContractsAssembly = typeof(ILinearTeam).Assembly,
        Title = "Linear",
        Description = "Linear MCP integration with declarative IntoChat.UI issue board and SNI-allowlisted egress.",
        Isolation = SoftwareIsolation.SandboxScript,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Http(
            "https://mcp.linear.app/mcp",
            new Dictionary<string, string> { ["LINEAR_API_KEY"] = "vault:linear/api-key" }),
        Scripts = ["scripts/linear-app.cs"],
        AllowedEgressSniHosts = ["api.linear.app", "mcp.linear.app"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ScreenPackageRegistry.Register(typeof(LinearApp), static () => LinearApp.Bundle);
    }
}
