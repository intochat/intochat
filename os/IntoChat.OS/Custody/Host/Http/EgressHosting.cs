using IntoChat.Host.Configuration;
using IntoChat.Sdk.Connectors.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Http;

public static class EgressHosting
{
    public static bool IsLocalHost(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return !string.Equals(configuration[IntoChatOSNames.TopologyKey], IntoChatOSNames.TopologyCloud, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(configuration["DOTNET_RUNNING_IN_CONTAINER"], "true", StringComparison.OrdinalIgnoreCase);
    }

    public static EgressHost HostOf(IConfiguration configuration)
        => IsLocalHost(configuration) ? EgressHost.OwnMachine : EgressHost.Hosted;

    public static IServiceCollection AddOsEgressHost(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddEgressHost(HostOf(configuration).LoopbackReachable);
    }
}
