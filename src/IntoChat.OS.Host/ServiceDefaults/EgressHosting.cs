using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.ServiceDefaults;

public static class EgressHosting
{
    public static EgressHost HostOf(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return BindPolicy.IsLocal(configuration) ? EgressHost.OwnMachine : EgressHost.Hosted;
    }

    public static IServiceCollection AddOsEgressHost(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddEgressHost(HostOf(configuration).LoopbackReachable);
    }
}
