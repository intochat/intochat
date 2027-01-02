using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Accounts;

public static class IdentityAuthenticationHosting
{
    public static IServiceCollection AddIdentityAuthentication(this IServiceCollection services)
    {
        services.AddCookieProtection();
        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultSignOutScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie()
            .AddScheme<AuthenticationSchemeOptions, LocalCallerAuthHandler>(IntoChatAuthSchemes.LocalCaller, _ => { });

        services.AddAuthorizationBuilder().AddPolicy(IntoChatAuthSchemes.Policy, policy =>
        {
            policy.AddAuthenticationSchemes(CookieAuthenticationDefaults.AuthenticationScheme, IntoChatAuthSchemes.LocalCaller);
            policy.RequireAuthenticatedUser();
        });

        services.ConfigureOptions<ConfigureSessionCookieOptions>();
        services.TryAddSingleton<ISessionIssuer, AccountSessionIssuer>();
        services.TryAddSingleton<IPresenceProof>(provider =>
            provider.GetRequiredService<IOptions<AuthOptions>>().Value.Posture == IdentityPosture.Open
                ? new PresenceProofValidator(
                    provider.GetRequiredService<IConfiguration>(),
                    provider.GetRequiredService<IntoChat.Sdk.Sandbox.Hosting.SovereignHome>())
                : DisabledPresenceProof.Instance);
        return services;
    }

    private sealed class ConfigureSessionCookieOptions(IOptions<IdentityHostOptions> host)
        : IConfigureNamedOptions<CookieAuthenticationOptions>
    {
        public void Configure(string? name, CookieAuthenticationOptions cookie)
        {
            if (name != CookieAuthenticationDefaults.AuthenticationScheme)
            {
                return;
            }

            cookie.Cookie.Name = host.Value.CookieName;
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            cookie.SlidingExpiration = true;
            cookie.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            cookie.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        }

        public void Configure(CookieAuthenticationOptions options) => Configure(Options.DefaultName, options);
    }
}
