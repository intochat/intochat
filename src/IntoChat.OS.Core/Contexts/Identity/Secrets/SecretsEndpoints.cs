using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Accounts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.Identity.Secrets;

internal static class SecretsEndpoints
{
    internal static void MapSecrets(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/secrets/{owner}", StoreAsync).WithMetadata(GuestSurface.Door.Instance);
    }

    private static async Task<IResult> StoreAsync(string owner, SecretInput body, ISecretVaultPort vault, HttpContext http, CancellationToken ct)
    {
        if (HttpCaller.Current(http) is not { } caller)
        {
            return Results.Unauthorized();
        }

        var isGuestRamVault = http.RequestServices.GetService<EphemeralSecretStore>() is { } guests
            && guests.Holds(owner)
            && string.Equals(caller.Brain.Value, owner, StringComparison.Ordinal);

        if (isGuestRamVault)
        {
            if (!GuestSecretVault.CanStore(caller) || caller.For?.Principal != owner)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }
        else
        {
            if (http.RequestServices.GetService<IBrainCapabilityPolicy>() is { } policy)
            {
                var decision = await policy.EvaluateAsync(caller.Brain.Value, BrainCapability.DurableSecrets, body.Name, ct).ConfigureAwait(false);
                if (!decision.Allowed)
                {
                    return ClaimPromptResult.FromDecision(decision);
                }
            }

            // If an expired or evicted try-* guest cookie arrives after its RAM entry vanished, prompt to claim
            // rather than leaking an opaque 403 Forbidden.
            if (GuestSurface.Is(caller))
            {
                var expiredDecision = CapabilityDecision.RequireClaim(
                    BrainCapability.DurableSecrets,
                    "Save your brain to store durable secrets.");
                return ClaimPromptResult.FromDecision(expiredDecision);
            }

            // The owner, or an agent for the owner; an app never stores into a durable vault here.
            if (caller.Actor is not (Actor.Person or Actor.Agent) || caller.For?.Principal != owner)
            {
                return Results.StatusCode(StatusCodes.Status403Forbidden);
            }
        }

        if (string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.Value))
        {
            return Results.BadRequest();
        }

        var result = await vault.Set(body.Name, body.Label ?? body.Name, body.Value, ct).ConfigureAwait(false);
        return result.Status switch
        {
            SecretVaultStatus.Ok when result.Secret is { } stored => Results.Ok(stored),
            SecretVaultStatus.Denied => isGuestRamVault
                ? Results.Problem("Secret quota or size limit exceeded.", statusCode: StatusCodes.Status409Conflict)
                : Results.StatusCode(StatusCodes.Status403Forbidden),
            _ => Results.Problem("Failed to store secret.", statusCode: StatusCodes.Status500InternalServerError),
        };
    }
}
