using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Secrets;

internal sealed record SecretInput(string Name, string? Label, string? Value);

internal static class SecretsEndpoints
{
    internal static void MapSecrets(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/secrets/{owner}", StoreAsync).WithMetadata(GuestSurface.Door.Instance);
    }

    private static async Task<IResult> StoreAsync(string owner, SecretInput body, ISecretVaultPort vault, HttpContext http, CancellationToken ct)
    {
        if (HttpCaller.Current(http) is not { } caller) { return Results.Unauthorized(); }

        var isGuestRamVault = http.RequestServices.GetService<EphemeralSecretStore>() is { } guests
            && guests.Holds(owner)
            && string.Equals(caller.Brain.Value, owner, StringComparison.Ordinal);

        if (await AuthorizeStoreAsync(owner, body.Name, caller, isGuestRamVault, http.RequestServices, ct).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }

        if (string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.Value))
        {
            return Results.BadRequest();
        }

        var result = await vault.Set(body.Name, body.Label ?? body.Name, body.Value, ct).ConfigureAwait(false);
        return MapStoreResult(result, isGuestRamVault);
    }

    private static async Task<IResult?> AuthorizeStoreAsync(
        string owner, string secretName, Caller caller, bool isGuestRamVault, IServiceProvider services, CancellationToken ct)
    {
        if (isGuestRamVault)
        {
            return GuestSecretVault.CanStore(caller) && caller.For?.Principal == owner
                ? null
                : Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        if (services.GetService<IBrainCapabilityPolicy>() is { } policy)
        {
            var decision = await policy.EvaluateAsync(caller.Brain.Value, BrainCapability.DurableSecrets, secretName, ct).ConfigureAwait(false);
            if (!decision.Allowed) { return ClaimPromptResult.FromDecision(decision); }
        }

        if (GuestSurface.Is(caller))
        {
            return ClaimPromptResult.FromDecision(CapabilityDecision.RequireClaim(BrainCapability.DurableSecrets, "Save your brain to store durable secrets."));
        }

        return caller.Actor is Actor.Person or Actor.Agent && caller.For?.Principal == owner
            ? null
            : Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    private static IResult MapStoreResult(SecretVaultResult result, bool isGuestRamVault) => result.Status switch
    {
        SecretVaultStatus.Ok when result.Secret is { } stored => Results.Ok(stored),
        SecretVaultStatus.Denied => isGuestRamVault
            ? Results.Problem("Secret quota or size limit exceeded.", statusCode: StatusCodes.Status409Conflict)
            : Results.StatusCode(StatusCodes.Status403Forbidden),
        _ => Results.Problem("Failed to store secret.", statusCode: StatusCodes.Status500InternalServerError),
    };
}
