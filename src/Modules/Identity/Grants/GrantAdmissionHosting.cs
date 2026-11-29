using DigitalBrain.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Grants;

namespace IntoChat.OS.Modules.Identity.Grants;

public static class GrantAdmissionHosting
{
    // The grant admission path, the same on every runtime: the AccessGate runs GrantAccessAdmissionStage, which runs the grant stage
    // over the directory's decision. A host or test may replace IIdentityClient (where the directory lives), never these.
    public static IServiceCollection AddGrantAdmission(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddEdgeGrantsCache();
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IGrantPolicySource, GrainGrantPolicySource>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ICallFilterStage, GrantCallFilterStage>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAccessAdmissionStage, GrantAccessAdmissionStage>());
        return services;
    }

    // One cache per host, injected wherever grants are read or invalidated.
    internal static IServiceCollection AddEdgeGrantsCache(this IServiceCollection services)
    {
        services.TryAddSingleton<EdgeGrantsCache>();
        services.TryAddSingleton<IEdgeGrantsCache>(sp => sp.GetRequiredService<EdgeGrantsCache>());
        return services;
    }
}
