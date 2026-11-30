using DigitalBrain.Capabilities.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Host.ServiceDefaults;

// Where an OS process runs, for its egress clients: loopback is the person's own only when the bind policy is local (a no-cloud
// install, a dev run), never on a hosted kernel. Every module that declares a loopback-allowed client calls this; the first
// registration wins, and all of them read the same configuration. This is the one place in the OS that names the person's own
// machine (EgressFacts).
public static class EgressHosting
{
    // The host of this configuration: the person's own machine only when the bind policy is local.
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
