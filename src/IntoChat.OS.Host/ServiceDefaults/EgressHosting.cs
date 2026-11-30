using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.ServiceDefaults;

// Where an OS process runs, for its egress clients: loopback is the person's own only when the bind policy is local (a no-cloud
// install, a dev run), never on a hosted kernel. Every module that declares a loopback-allowed client calls this; the first
// registration wins, and all of them read the same configuration.
public static class EgressHosting
{
    public static IServiceCollection AddOsEgressHost(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services.AddEgressHost(BindPolicy.IsLocal(configuration));
    }
}
