using DigitalBrain.Access;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Http;

/// <summary>
/// Shared ASP.NET Core endpoint convention for owner-stood brain routes:
/// authenticates via <see cref="IntoChatAuthSchemes.Policy"/>, decides membership via <see cref="BrainRouteGroups.Decide"/>,
/// stands the caller as owner via <see cref="BrainRouteGroups.Stood"/>, and enters <see cref="EdgeAuthority"/>.
/// </summary>
public static class BrainStandingExtensions
{
    public static RouteGroupBuilder RequireBrainOwner(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        return group
            .RequireAuthorization(IntoChatAuthSchemes.Policy)
            .AddEndpointFilter(async (context, next) =>
            {
                var http = context.HttpContext;
                var caller = http.RequestServices.GetService<ICallerAmbient>()?.Current;
                if (caller is null)
                {
                    return Results.Unauthorized();
                }

                var brain = caller.Brain.Value;
                if (await BrainRouteGroups.Decide(http, brain).ConfigureAwait(false) is { } denied)
                {
                    return denied;
                }

                var stood = BrainRouteGroups.Stood(http, brain);
                if (stood is null || !stood.IsOwnerPresent)
                {
                    return Results.StatusCode(StatusCodes.Status403Forbidden);
                }

                using (http.RequestServices.GetRequiredService<EdgeAuthority>().Enter(stood))
                {
                    return await next(context).ConfigureAwait(false);
                }
            });
    }
}
