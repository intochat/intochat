using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Host.ServiceDefaults;
using IntoChat.Modules.Identity.Edge;
using IntoChat.Modules.Identity.Edge.Proofs;
using IntoChat.Modules.Identity.External;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Identity.Accounts;

public static class CallerProofsHosting
{
    private const int DefaultThrottlePermitLimit = 30;
    private static readonly TimeSpan DefaultThrottleWindow = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddCallerProofs(this IServiceCollection services)
    {
        services.TryAddScoped<CallerProofs>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICallerProof, BasicBootstrapProof>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICallerProof, PresenceProofSource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ICallerProof, LoopbackAgentProof>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, TrustedIssuersValidation>());
        services.TryAddSingleton<TrustedIssuerKeys>();
        services.TryAddSingleton<IServiceAssertions, ServiceAssertions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, ServiceSignerValidation>());
        services.TryAddSingleton<IServiceAssertionSigner, ServiceAssertionSigner>();
        services.TryAddSingleton<IRequestThrottle>(provider =>
            new SlidingWindowThrottle(DefaultThrottlePermitLimit, DefaultThrottleWindow, provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<OpenPostureLoopback.OpenPostureExit>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NetworkSignInGuard>());
        return services;
    }
}
