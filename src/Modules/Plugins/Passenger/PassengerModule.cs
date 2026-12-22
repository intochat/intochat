using IntoChat.OS.Capabilities.Http;
using IntoChat.OS.Invocation;
using IntoChat.OS.Modules.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Passenger;

public static class PassengerHosting
{
    public const string ManifestName = "passenger";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        RuntimeProtocol.Register(PluginsWebJsonContext.Default);
        services.AddEgressClient(PassengerBinary.HttpClientName, EgressPolicy.Public);
        services.TryAddSingleton<PassengerBinary>();
    }
}
