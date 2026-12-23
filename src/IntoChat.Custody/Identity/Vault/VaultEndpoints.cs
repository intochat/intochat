using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Secrets;
using IntoChat.Host.Http.Surface;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.Host.Vault;

internal sealed record SecretInput(string Name, string? Label, string? Value);

internal static class VaultEndpoints
{
    internal static void MapVault(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/secrets/{owner}", StoreAsync).WithMetadata(GuestSurface.Door.Instance);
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
}
