using System.Reflection;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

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
