using DigitalBrain.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Orleans.Hosting;

namespace IntoChat.OS.Kernel.AspireServer;

public static class OrleansDashboard
{
    public const string Path = "/orleans";

    public static ISiloBuilder AddOrleansDashboard(this ISiloBuilder silo, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(silo);
        if (enabled)
        {
            _ = Orleans.Dashboard.ServiceCollectionExtensions.AddDashboard(silo);
        }

        return silo;
    }

    public static WebApplication MapOrleansDashboard(this WebApplication app, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (enabled)
        {
            _ = Orleans.Dashboard.ServiceCollectionExtensions.MapOrleansDashboard(app, routePrefix: Path)
                .AddEndpointFilter(RequireCallerFilter);
        }

        return app;
    }

    private static async ValueTask<object?> RequireCallerFilter(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        var isAuthenticated = context.HttpContext.RequestServices.GetService<ICallerAmbient>()?.Current is not null;
        return isAuthenticated ? await next(context).ConfigureAwait(false) : Results.Unauthorized();
    }
}
