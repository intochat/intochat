using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Modules.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Host.Vault;

internal sealed record SecretInput(string Name, string? Label, string? Value);

internal static class VaultEndpoints
{
    internal static void MapVault(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/secrets/{owner}", StoreAsync).WithMetadata(GuestSurface.Door.Instance);

        var brainSecrets = BrainRouteGroups.Brain(endpoints, "/secrets").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        brainSecrets.AddEndpointFilter(RequireBrainOwnerAsync);
        brainSecrets.MapGet("", async (string brainId, HttpContext http, AuthorityNeurons neurons) =>
            Results.Ok(await neurons.BrainVault(Scope(http, brainId)).List()));
        brainSecrets.MapPut("/{name}", PutBrainSecretAsync);
        brainSecrets.MapDelete("/{name}", async (string brainId, string name, HttpContext http, AuthorityNeurons neurons) =>
        {
            await neurons.BrainVault(Scope(http, brainId)).Remove(name);
            return Results.NoContent();
        });
    }

    private static async Task<IResult> StoreAsync(
        string owner, SecretInput body, ISecretVaultPort vault, HttpContext http, CancellationToken ct)
    {
        if (HttpCaller.Current(http) is not { } caller) { return Results.Unauthorized(); }
        if (caller.For?.Principal != owner) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.Value)) { return Results.BadRequest(); }

        var result = await vault.Set(body.Name, body.Label ?? body.Name, body.Value, ct).ConfigureAwait(false);
        return result.Status switch
        {
            SecretVaultStatus.Ok when result.Secret is { } stored => Results.Ok(stored),
            SecretVaultStatus.Denied => Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.Problem("Failed to store secret.", statusCode: StatusCodes.Status500InternalServerError),
        };
    }

    private static async Task<IResult> PutBrainSecretAsync(
        string brainId, string name, SecretInput body, HttpContext http, AuthorityNeurons neurons)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body.Value)) { return Results.BadRequest(); }
        await neurons.BrainVault(Scope(http, brainId)).Set(name, body.Label ?? name, body.Value);
        return Results.NoContent();
    }

    private static string Scope(HttpContext http, string brainId) => BrainScope.Create(HttpCaller.RequiredPerson(http).Account, brainId).Id;

    private static async ValueTask<object?> RequireBrainOwnerAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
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
