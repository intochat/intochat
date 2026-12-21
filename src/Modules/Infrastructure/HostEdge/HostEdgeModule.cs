using System.Reflection;
using DigitalBrain.Modules;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Infrastructure.Workspace;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Modules.Infrastructure.HostEdge;

[Module(ManifestName)]
public sealed class HostEdgeModule : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "host-edge";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static Assembly? Contracts => typeof(IWorkspaceFs).Assembly;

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
