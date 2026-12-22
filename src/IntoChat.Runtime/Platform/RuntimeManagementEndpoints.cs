using System.Reflection;
using IntoChat.Brains;
using Microsoft.AspNetCore.Mvc;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity.Contracts.Accounts;

namespace IntoChat.Kernel.Platform;

internal static class RuntimeManagementEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        BrainRouteGroups.Session(endpoints, "/management/v1")
            .MapGet("/observation", ObserveAsync);
    }

    private static async Task<IResult> ObserveAsync(string brainId, HttpContext http,
        [FromServices] IIdentityClient identity, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (http.User.Identity?.IsAuthenticated != true) { return Results.Unauthorized(); }
        var caller = HttpCaller.RequiredPerson(http);
        var owner = await identity.OwnerOfBrain(brainId).WaitAsync(ct);
        if (owner is null || owner.AccountId != caller.Account || owner.OwnerPrincipalId != caller.Principal)
        {
            return Results.NotFound();
        }
        var scope = BrainScope.Create(owner.AccountId, brainId).Id;
        if (await identity.Membership(scope, caller.Principal).WaitAsync(ct) is null)
        {
            return Results.NotFound();
        }
        var version = typeof(RuntimeManagementEndpoints).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";
        return Results.Ok(new RuntimeObservation(1, version, owner.AccountId, brainId,
            await identity.BrainExists(scope).WaitAsync(ct), ["observe"]));
    }
}
