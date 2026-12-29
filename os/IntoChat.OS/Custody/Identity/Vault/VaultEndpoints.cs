using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Http;
using IntoChat.Host.Http.Surface;
using IntoChat.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Http;
using IntoChat.Sdk.Sandbox.Hosting;
using IntoChat.Sdk.Secrets;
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
        brainSecrets.MapGet("", async (string brainId, AuthorityNeurons neurons, CallerAuthority edge) =>
        {
            var scope = Scope(brainId);
            using var _ = edge.EnterKernel(new BrainId(scope));
            return Results.Ok(await neurons.BrainVault(scope).List());
        });
        brainSecrets.MapPut("/{name}", PutBrainSecretAsync);
        brainSecrets.MapDelete("/{name}", async (string brainId, string name, AuthorityNeurons neurons, CallerAuthority edge) =>
        {
            var scope = Scope(brainId);
            using var _ = edge.EnterKernel(new BrainId(scope));
            await neurons.BrainVault(scope).Remove(name);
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
        string brainId, string name, SecretInput body, AuthorityNeurons neurons, CallerAuthority edge)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(body.Value)) { return Results.BadRequest(); }
        var scope = Scope(brainId);
        using var _ = edge.EnterKernel(new BrainId(scope));
        await neurons.BrainVault(scope).Set(name, body.Label ?? name, body.Value);
        return Results.NoContent();
    }

    private static string Scope(string brainId) => new BrainId(brainId).Value;

    private static async ValueTask<object?> RequireBrainOwnerAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (HttpCaller.Current(http) is not { } caller) { return Results.Unauthorized(); }
        if (caller.Actor is not Actor.Person person || http.Request.RouteValues["brainId"] is not string brainId)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var identity = http.RequestServices.GetRequiredService<IIdentityClient>();
        var scope = new BrainId(brainId).Value;
        var targetBrain = new BrainId(scope);
        if (!caller.IsPersonInPerson(targetBrain)
            && !(caller.IsOwnerPresent && caller.Brain == targetBrain && caller.Conversation is null && !caller.RemoteVerified))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var member = await identity.Membership(scope, person.Principal).WaitAsync(http.RequestAborted);
        if (member is null || member.Role != MemberRole.Owner || member.AccountId != person.Account || member.PrincipalId != person.Principal)
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return await next(context);
    }
}
