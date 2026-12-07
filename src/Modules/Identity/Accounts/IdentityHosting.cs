using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http.Surface;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.Identity.Directory;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.Identity.Accounts;

public static class IdentityHosting
{
    private sealed class IdentityRegistration;

    public static void AddIdentity(this IServiceCollection services)
    {
        if (services.Any(service => service.ServiceType == typeof(IdentityRegistration))) { return; }
        services.AddSingleton<IdentityRegistration>();
        IntoChat.OS.Host.Modules.OsModule.InitializeConfigurationRoot();
        services.AddForwardedHeadersSetup();
        services.TryAddSingleton(TimeProvider.System);
        // The platform endpoints resolve Authority grains through it; a web host that brings its own grain factory gets it here.
        services.TryAddSingleton<AuthorityNeurons>();
        services.AddOptions<AuthOptions>().BindConfiguration(AuthKeys.SectionName)
            .Validate(options => options.Posture is not null,
                $"Configure {AuthKeys.Posture} (Open or Secured) before starting the host.")
            .Validate(options => string.IsNullOrEmpty(options.Username) == string.IsNullOrEmpty(options.Password),
                "A Basic bootstrap credential needs both IntoChatOS:Auth:Username and IntoChatOS:Auth:Password, or neither.")
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, IntoChat.OS.Modules.Identity.External.TrustedIssuersValidation>());
        services.TryAddSingleton<IntoChat.OS.Modules.Identity.External.TrustedIssuerKeys>();
        services.TryAddSingleton<IServiceAssertions, IntoChat.OS.Modules.Identity.External.ServiceAssertions>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AuthOptions>, IntoChat.OS.Modules.Identity.External.ServiceSignerValidation>());
        services.TryAddSingleton<IServiceAssertionSigner, IntoChat.OS.Modules.Identity.External.ServiceAssertionSigner>();
        // External sign-in's throttle: per network prefix, per silo.
        services.TryAddSingleton<DigitalBrain.Runtime.Http.Surface.IRequestThrottle>(provider =>
            new DigitalBrain.Runtime.Http.Surface.SlidingWindowThrottle(30, TimeSpan.FromMinutes(1), provider.GetRequiredService<TimeProvider>()));
        services.AddOptions<IdentityHostOptions>().BindConfiguration(IdentityHostOptions.SectionName)
            .Validate(options => options.Validate(), "Identity host names must not be empty.")
            .ValidateOnStart();
        // Beyond loopback, in every topology: no start without a sign-in module, the bootstrap credential or the opt-in, and no
        // built-in registration (NetworkSignIn). The exit is replaceable so a test host does not end the test process.
        services.TryAddSingleton<IntoChat.OS.Host.ServiceDefaults.OpenPostureLoopback.OpenPostureExit>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Hosting.IHostedService, NetworkSignInGuard>());
        services.AddDataProtection();
        services.AddOptions<Microsoft.AspNetCore.DataProtection.DataProtectionOptions>()
            .Configure<IOptions<IdentityHostOptions>>((protection, host) => protection.ApplicationDiscriminator = host.Value.ProtectionApplicationName);
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie()
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, BasicBootstrapAuthHandler>(
                IntoChatAuthSchemes.Basic, _ => { })
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, LocalOwnerAuthHandler>(
                IntoChatAuthSchemes.LocalOwner, _ => { })
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, LocalLoopbackMcpAuthHandler>(
                IntoChatAuthSchemes.LocalLoopbackMcp, _ => { });
        services.AddAuthorizationBuilder()
            .AddPolicy(IntoChatAuthSchemes.Policy, policy =>
            {
                policy.AddAuthenticationSchemes(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    IntoChatAuthSchemes.Basic,
                    IntoChatAuthSchemes.LocalOwner);
                policy.RequireAuthenticatedUser();
            })
            .AddPolicy(IntoChatAuthSchemes.McpPolicy, policy =>
            {
                policy.AddAuthenticationSchemes(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    IntoChatAuthSchemes.Basic,
                    IntoChatAuthSchemes.LocalOwner,
                    IntoChatAuthSchemes.LocalLoopbackMcp);
                policy.RequireAuthenticatedUser();
            });
        services.AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
            .Configure<IOptions<IdentityHostOptions>>((cookie, host) =>
            {
                cookie.Cookie.Name = host.Value.CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.SlidingExpiration = true;
                cookie.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                cookie.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });
        IntoChat.OS.Modules.Identity.External.GoogleOAuthSignIn.Register(services);
        services.TryAddSingleton<DigitalBrain.Runtime.Http.ISessionIssuer, AccountSessionIssuer>();
        services.TryAddSingleton<IPresenceProof>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.Posture == IdentityPosture.Open
                ? new PresenceProofValidator(provider.GetService<Microsoft.Extensions.Configuration.IConfiguration>())
                : DisabledPresenceProof.Instance);
        services.AddOptions<EphemeralBrainOptions>().BindConfiguration(EphemeralBrainOptions.SectionName);
        services.TryAddSingleton(provider => new EphemeralBrainRegistry(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<EphemeralBrainOptions>>(),
            () => provider.GetService<DigitalBrain.Brains.IBrainResidencyStorage>(),
            provider.GetService<IntoChat.OS.Modules.Identity.Authority.AuthorityMirror>()));
        services.TryAddSingleton<DigitalBrain.Brains.IBrainResidencyRegistry>(provider => provider.GetRequiredService<EphemeralBrainRegistry>());
        services.TryAddSingleton<DigitalBrain.Brains.IBrainCapabilityPolicy, DigitalBrain.Brains.DefaultBrainCapabilityPolicy>();
        services.TryAddSingleton(provider =>
        {
            var limit = Math.Max(1, provider.GetRequiredService<IOptions<EphemeralBrainOptions>>().Value.MintPerMinutePerIpPrefix);
            return new Day0EphemeralBootstrap.MintThrottle(
                new DigitalBrain.Runtime.Http.Surface.SlidingWindowThrottle(limit, TimeSpan.FromMinutes(1), provider.GetRequiredService<TimeProvider>()));
        });
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Hosting.IHostedService, EphemeralBrainSweeper>());
        services.AddProblemDetails();
        services.AddKernelCors();
        services.TryAddSingleton(LocalBrainAccess);
    }

    // Brain access from the directory under the configured posture. A hosted deployment wraps the directory instead.
    public static IBrainAccess LocalBrainAccess(IServiceProvider provider)
    {
        var directory = new DirectoryBrainAccess(provider.GetRequiredService<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient>());
        return provider.GetRequiredService<IOptions<AuthOptions>>().Value.Posture == IdentityPosture.Open
            ? new OpenOwnerBrainAccess(directory) : directory;
    }

    public static void UsePlatformHttp(this WebApplication app, Action<WebApplication>? beforeAccountSession = null)
    {
        app.UseProblemDetailsExceptionHandler();
        app.UseKernelCors();
        app.UseDay0EphemeralBootstrap();
        app.UseModuleHttpSurfaces();
        app.UseAuthentication();
        app.UseAuthorization();
        beforeAccountSession?.Invoke(app);
        app.UseAccountSession();
    }

    public static void UseProblemDetailsExceptionHandler(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseExceptionHandler(static errorApp =>
        {
            errorApp.Run(async context =>
            {
                var feature = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
                var exception = feature?.Error;
                var statusCode = exception switch
                {
                    UnauthorizedAccessException => StatusCodes.Status403Forbidden,
                    ArgumentException => StatusCodes.Status400BadRequest,
                    KeyNotFoundException => StatusCodes.Status404NotFound,
                    _ => StatusCodes.Status500InternalServerError,
                };

                var title = statusCode switch
                {
                    StatusCodes.Status400BadRequest => "Bad Request",
                    StatusCodes.Status403Forbidden => "Forbidden",
                    StatusCodes.Status404NotFound => "Not Found",
                    _ => "An unexpected error occurred.",
                };
                var detail = statusCode == StatusCodes.Status500InternalServerError
                    ? "An unexpected server error occurred."
                    : exception?.Message;

                await Results.Problem(
                    detail: detail,
                    instance: context.Request.Path,
                    statusCode: statusCode,
                    title: title).ExecuteAsync(context).ConfigureAwait(false);
            });
        });
    }
}
