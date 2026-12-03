using DigitalBrain.Access;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using IntoChat.OS.Modules.Identity.Authority;

namespace IntoChat.OS.Modules.Identity.Grants;

public static class GrantAdmissionHosting
{
    // The grant admission path, the same on every runtime: the AccessGate runs GrantAccessAdmissionStage, which decides
    // through IGrantPolicySource over the directory's authority state.
    public static IServiceCollection AddGrantAdmission(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<AuthorityMirror>();
        services.TryAddSingleton<IGrantPolicySource, GrainGrantPolicySource>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAccessAdmissionStage, GrantAccessAdmissionStage>());
        return services;
    }
}
