using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Identity.Accounts;
using IntoChat.Sdk.Identity;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IntoChat.Identity.Hosting;

internal sealed class IdentityBrainMembership(IIdentityClient identity) : IntoChat.Sdk.Identity.IBrainMembership
{
    public async Task<string[]> BrainsOf(string personId, CancellationToken cancellationToken = default)
        => [.. (await identity.BrainsOf(personId).WaitAsync(cancellationToken).ConfigureAwait(false)).Select(brain => brain.Id)];
}

public static class IdentityBrainMembershipHosting
{
    public static IServiceCollection AddIdentityBrainMembership(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IntoChat.Sdk.Identity.IBrainMembership, IdentityBrainMembership>();
        return services;
    }
}

public static class ModuleEndpoints
{
    public static WebApplication MapIntoChatOSModules(this WebApplication app)
    {
        foreach (var http in app.Services.GetServices<IHttpModule>()) { http.Configure(app); }
        app.MapModuleHttpSurfaces().WithMetadata(AccountSession.FrameworkSurface.Instance);
        return app;
    }
}

public static class PlatformApplicationHosting
{
    public static IHostApplicationBuilder AddIntoChatOSPlatform(this IHostApplicationBuilder builder)
    {
        builder.Services.AddCookieProtection();
        builder.Services.AddIntoChatOSPlatformServices(builder.Configuration);
        return builder;
    }
}
