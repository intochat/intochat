using System.Reflection;
using IntoChat.Host.Execution;
using IntoChat.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.Modules.Infrastructure.HostEdge;

public static class HostEdgeHosting
{
    public const string ManifestName = "host-edge";

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        _ = configuration;
        services.TryAddSingleton<ISessionRootLease, SessionRootLeaseStore>();
        services.TryAddSingleton<IConsentedFolderRootSource, ConsentedFolderRootSourceAdapter>();
        services.TryAddSingleton<IToolEnvironmentProbe, CachedToolEnvironmentProbe>();
        services.TryAddSingleton<HostEdgeRootResolver>();
    }
}
