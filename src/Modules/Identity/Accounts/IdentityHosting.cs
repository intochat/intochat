using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Modules;
using IntoChat.OS.Host.ServiceDefaults;
using IntoChat.OS.Modules.Identity.Authority;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Edge;
using IntoChat.OS.Modules.Identity.Edge.Proofs;
using IntoChat.OS.Modules.Identity.External;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

public static class IdentityHosting
{
    private sealed class IdentityRegistration;

    public static void AddIdentity(this IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(IdentityRegistration))) { return; }
        services.AddSingleton<IdentityRegistration>();
        OsModule.InitializeConfigurationRoot();
        services.AddForwardedHeadersSetup();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<AuthorityNeurons>();
        RegisterIdentityOptions(services);
        RegisterEdgeProofsAndIssuers(services);
        RegisterIdentityAuthentication(services);
        RegisterEphemeralServices(services);
        services.AddProblemDetails();
        services.AddKernelCors();
        services.TryAddSingleton(LocalBrainAccess);
    }

    private static void RegisterIdentityOptions(IServiceCollection services)
    {
        services.AddOptions<AuthOptions>().BindConfiguration(AuthKeys.SectionName)
            .Validate(options => options.Posture is not null, $"Configure {AuthKeys.Posture} (Open or Secured) before starting the host.")
            .Validate(options => string.IsNullOrEmpty(options.Username) == string.IsNullOrEmpty(options.Password),
                "A Basic bootstrap credential needs both IntoChatOS:Auth:Username and IntoChatOS:Auth:Password, or neither.")
            .ValidateOnStart();
        services.AddOptions<EdgeOptions>().BindConfiguration(EdgeOptions.SectionName);
        services.AddOptions<IdentityHostOptions>().BindConfiguration(IdentityHostOptions.SectionName)
            .Validate(options => options.Validate(), "Identity host names must not be empty.")
            .ValidateOnStart();
    }

    private static void RegisterEdgeProofsAndIssuers(IServiceCollection services)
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
            new SlidingWindowThrottle(30, TimeSpan.FromMinutes(1), provider.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton<OpenPostureLoopback.OpenPostureExit>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NetworkSignInGuard>());
    }

    private static void RegisterIdentityAuthentication(IServiceCollection services)
    {
        services.AddCookieProtection();
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie()
            .AddScheme<AuthenticationSchemeOptions, LocalEdgeAuthHandler>(IntoChatAuthSchemes.LocalEdge, _ => { });
        services.AddAuthorizationBuilder().AddPolicy(IntoChatAuthSchemes.Policy, policy =>
        {
            policy.AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme, IntoChatAuthSchemes.LocalEdge);
            policy.RequireAuthenticatedUser();
        });
        ConfigureSessionCookie(services);
        GoogleOAuthSignIn.Register(services);
        services.TryAddSingleton<ISessionIssuer, AccountSessionIssuer>();
        services.TryAddSingleton<IPresenceProof>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.Posture == IdentityPosture.Open
                ? new PresenceProofValidator(provider.GetService<IConfiguration>())
                : DisabledPresenceProof.Instance);
    }

    private static void ConfigureSessionCookie(IServiceCollection services)
    {
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<IdentityHostOptions>>((cookie, host) =>
            {
                cookie.Cookie.Name = host.Value.CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.SlidingExpiration = true;
                cookie.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                cookie.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            });
    }

    private static void RegisterEphemeralServices(IServiceCollection services)
    {
        services.AddOptions<EphemeralBrainOptions>().BindConfiguration(EphemeralBrainOptions.SectionName)
            .PostConfigure<IConfiguration>((opts, config) =>
            {
                if (IntoChatOSNames.IsSovereignTopology(config[IntoChatOSNames.TopologyKey])
                    && SovereignBootModes.TryParse(config[IntoChatOSNames.BootModeKey], out var mode)
                    && mode == SovereignBootMode.Ephemeral)
                {
                    opts.MaxTrialTurns = int.MaxValue;
                }
            });
        services.TryAddSingleton(provider => new EphemeralBrainRegistry(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<EphemeralBrainOptions>>(),
            () => provider.GetService<IBrainResidencyStorage>(),
            provider.GetService<AuthorityMirror>()));
        services.TryAddSingleton<IBrainResidencyRegistry>(provider => provider.GetRequiredService<EphemeralBrainRegistry>());
        services.TryAddSingleton<IBrainCapabilityPolicy, DefaultBrainCapabilityPolicy>();
        services.TryAddSingleton(provider =>
        {
            var limit = Math.Max(1, provider.GetRequiredService<IOptions<EphemeralBrainOptions>>().Value.MintPerMinutePerIpPrefix);
            return new Day0EphemeralBootstrap.MintThrottle(new SlidingWindowThrottle(limit, TimeSpan.FromMinutes(1), provider.GetRequiredService<TimeProvider>()));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, EphemeralBrainSweeper>());
    }

    public static IBrainAccess LocalBrainAccess(IServiceProvider provider)
    {
        var directory = new DirectoryBrainAccess(provider.GetRequiredService<IIdentityClient>());
        return provider.GetRequiredService<IOptions<AuthOptions>>().Value.Posture == IdentityPosture.Open
            ? new OpenOwnerBrainAccess(directory) : directory;
    }

    public static void UsePlatformHttp(this WebApplication app, Action<WebApplication>? beforeAccountSession = null)
    {
        app.UseProblemDetailsExceptionHandler();
        app.UseKernelCors();
        app.UseModuleHttpSurfaces();
        app.UseAuthentication();
        app.UseAuthorization();
        beforeAccountSession?.Invoke(app);
        app.UseAccountSession();
    }
}
