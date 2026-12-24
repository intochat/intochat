using IntoChat.Capabilities.Http;
using IntoChat.Invocation;
using IntoChat.Modules.Plugins;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Passenger;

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
