using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Entries;

internal sealed record EntryInput(EntryKind? Kind, string? Value);

internal static class BrainEntriesEndpoints
{
    internal static void MapBrainEntries(this IEndpointRouteBuilder endpoints)
    {
        var group = BrainRouteGroups.Brain(endpoints, "/entries").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        group.AddEndpointFilter(RequireOwnerAsync);

        group.MapGet("", async (string brainId, HttpContext http, AuthorityNeurons neurons) =>
            Results.Ok(await neurons.Entries(Scope(http, brainId)).List()));

        group.MapPut("/{name}", PutEntryAsync);

        group.MapDelete("/{name}", async (string brainId, string name, HttpContext http, AuthorityNeurons neurons) =>
        {
            await neurons.Entries(Scope(http, brainId)).Remove(name);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> PutEntryAsync(string brainId, string name, EntryInput input, HttpContext http, AuthorityNeurons neurons)
    {
        if (input.Kind is not { } kind || string.IsNullOrEmpty(input.Value)) { return Results.BadRequest(); }
        try
        {
            await neurons.Entries(Scope(http, brainId)).Put(name, kind, input.Value);
            return Results.NoContent();
        }
        catch (ArgumentException error)
        {
            return Results.Json(new IdentityErrorPayload(error.Message), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    private static string Scope(HttpContext http, string brainId) => BrainScope.Create(HttpCaller.RequiredPerson(http).Account, brainId).Id;

    private static async ValueTask<object?> RequireOwnerAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (HttpCaller.Current(http) is not { } caller) { return Results.Unauthorized(); }
        if (caller.Actor is not Actor.Person person || http.Request.RouteValues["brainId"] is not string brainId)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var identity = http.RequestServices.GetRequiredService<IIdentityClient>();
        var scope = BrainScope.Create(person.Account, brainId).Id;
        var member = await identity.Membership(scope, person.Principal).WaitAsync(http.RequestAborted);
        if (member is null || member.Role != MemberRole.Owner || member.AccountId != person.Account || member.PrincipalId != person.Principal)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
