using System.Net;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Host.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.AspireServer;

// Co-hosted in the silo when built for managed local/container dev; excluded under Native AOT (`INTOCHAT_OS_AOT`) where
// CreatorApp renders the live 3D neuron topology over StreamBrainActivity without Razor/reflection dashboard dependencies.
public static class OrleansDashboard
{
    public const string Path = "/orleans";

    public static WebApplication MapOrleansDashboard(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
#if !INTOCHAT_OS_AOT
        if (app.Services.GetRequiredService<IntoChatOSServerBuilder>().Dashboard)
        {
            Orleans.Dashboard.ServiceCollectionExtensions.MapOrleansDashboard(app, routePrefix: Path)
                .AddEndpointFilter(async (context, next) =>
                {
                    var isAuthenticated = context.HttpContext.RequestServices.GetService<DigitalBrain.Access.ICallerAmbient>()?.Current is not null;
                    if (!isAuthenticated) { return Results.Unauthorized(); }
                    return await next(context).ConfigureAwait(false);
                });
        }
#endif
        return app;
    }
}
