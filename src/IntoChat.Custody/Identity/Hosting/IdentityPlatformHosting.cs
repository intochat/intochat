using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity.Accounts;
using IntoChat.Capabilities.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace IntoChat.Modules.Identity.Hosting;

public sealed class AccessPolicyValidation(IServiceProvider services) : IStartupTask
{
    public Task Execute(CancellationToken cancellationToken)
    {
        _ = services.GetService<IPresenceProof>();
        _ = services.GetService<IBrainAccess>();

        if (!services.GetServices<IIncomingGrainCallFilter>().OfType<SiloAccessCallFilter>().Any())
        {
            throw new InvalidOperationException("Fail-closed security check: SiloAccessCallFilter is not registered as an IIncomingGrainCallFilter on the silo.");
        }

        if (services.GetService<IntoChat.Access.IAppGrantStore>() is null)
        {
            throw new InvalidOperationException("Fail-closed security check: IAppGrantStore is not registered.");
        }

        return Task.CompletedTask;
    }
}

internal sealed class IdentityBrainMembership(IIdentityClient identity) : Host.Brains.IBrainMembership
{
    public async Task<string[]> BrainsOf(string personId, CancellationToken cancellationToken = default)
        => [.. (await identity.BrainsOf(personId).WaitAsync(cancellationToken).ConfigureAwait(false)).Select(brain => brain.Id)];
}

public static class IdentityBrainMembershipHosting
{
    public static IServiceCollection AddIdentityBrainMembership(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<Host.Brains.IBrainMembership, IdentityBrainMembership>();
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
        builder.UseOrleans(silo => silo.AddIntoChatOSPlatform());
        return builder;
    }
}
