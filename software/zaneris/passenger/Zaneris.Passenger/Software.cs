using IntoChat.Capabilities.Http;
using IntoChat.Invocation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Zaneris.Passenger;

[SoftwarePackage("zaneris", "passenger", "1.0.0")]
public sealed class PassengerPackage : ISoftware
{
    public static readonly SoftwareId PackageId = new("zaneris", "passenger");

    public static SoftwareDescriptor Descriptor => new(PackageId, "1.0.0")
    {
        SoftwareType = typeof(PassengerPackage),
        ConfigureServicesAction = ConfigureServices,
        Title = "Passenger IDE",
        Description = "Semantic C# and multi-language IDE exposed over MCP for symbol search, usages, diagnostics, refactoring, and builds.",
        Isolation = SoftwareIsolation.DevContainer,
        AllowOsNativeFallback = true,
        Mcp = SoftwareMcp.Stdio("passenger", ["--mcp"]),
        Scripts = ["scripts/engineering.cs"],
        Knowledge = ["knowledge/synapses.json"],
    };

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(PassengerJsonContext.Default);
        services.AddEgressClient(PassengerBinary.HttpClientName, EgressPolicy.Public);
        services.TryAddSingleton<PassengerBinary>();
    }
}
