using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http.Surface;
using IntoChat.Identity.Edge;
using IntoChat.Identity.Edge.Proofs;
using IntoChat.Identity.External;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Accounts;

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
        services.AddMemoryCache();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, TrustedIssuersValidation>());
        services.TryAddSingleton<TrustedIssuerKeys>();
        services.TryAddSingleton<JtiReplayGuard>();
        services.TryAddSingleton<IServiceAssertions, ServiceAssertions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, ServiceSignerValidation>());
        services.TryAddSingleton<IServiceAssertionSigner, ServiceAssertionSigner>();
        services.TryAddSingleton<IRequestThrottle>(provider =>
            new SlidingWindowThrottle(DefaultThrottlePermitLimit, DefaultThrottleWindow, provider.GetRequiredService<TimeProvider>()));
        return services;
    }
}
