using System.Security.Claims;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.External;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal static partial class IdentityEndpoints
{
    private const string PrincipalClaim = SessionClaims.Principal;

    public static void Map(IEndpointRouteBuilder routes)
    {
        routes.MapGet(AccountSession.CheckPath, static () => Results.NoContent()).WithMetadata(GuestSurface.Door.Instance);
        routes.MapGet(AccountSession.CapabilitiesPath, Capabilities).AllowAnonymous().WithMetadata(GuestSurface.Door.Instance);
        routes.MapPost(PresenceProof.ExchangePath, ExchangeLocalPresence);
        if (routes.ServiceProvider.GetRequiredService<IOptions<IdentityHostOptions>>().Value.BuiltInPasswordEndpoints)
        {
            if (NetworkSignInGuard.Configured(routes.ServiceProvider).OpenRegistration) { routes.MapPost("/identity/register", RegisterAsync); }
            routes.MapPost("/identity/login", LoginAsync);
        }

        ExternalSignIn.Map(routes);
        GoogleOAuthSignIn.Map(routes);
        MapSessionAndBrainRoutes(routes);
        MapGrantRoutes(routes);
    }

    private static void MapSessionAndBrainRoutes(IEndpointRouteBuilder routes)
    {
        routes.MapGet("/identity/session", Session).WithMetadata(GuestSurface.Door.Instance);
        routes.MapGet("/identity/residency", Residency).WithMetadata(GuestSurface.Door.Instance);
        routes.MapPost("/identity/claim", ClaimAsync).WithMetadata(GuestSurface.Door.Instance).AddEndpointFilter<IpThrottleFilter>();
        routes.MapPost("/identity/session/brain", SelectBrainAsync);
        routes.MapPost("/identity/logout", LogoutAsync).WithMetadata(GuestSurface.Door.Instance);
        routes.MapPost("/identity/brains", CreateBrainAsync);
        routes.MapGet("/identity/brains", BrainsAsync).WithMetadata(GuestSurface.Door.Instance);
    }

    private static void MapGrantRoutes(IEndpointRouteBuilder routes)
    {
        var grants = BrainRouteGroups.Brain(routes, "/grants").WithMetadata(BrainRouteGroups.GuestClosed.Instance);
        grants.MapGet("", async (string brainId, HttpContext http, [FromServices] IIdentityClient identity, CancellationToken ct) =>
            Results.Ok(await identity.ListGrants(BrainScope.Create(HttpCaller.RequiredPerson(http).Account, brainId).Id).WaitAsync(ct)));
        grants.MapPost("", async (string brainId, Grant input, [FromServices] IIdentityClient identity, CancellationToken ct) =>
        {
            try { return Results.Ok(await identity.GrantAsOwner(brainId, Grant.Normalize(input)).WaitAsync(ct)); }
            catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        });
        grants.MapPost("/revoke", RevokeGrantAsync);
    }

    private static async Task<IResult> RevokeGrantAsync(
        string brainId, RevokeGrant input, [FromServices] IIdentityClient identity, CancellationToken ct)
    {
        try
        {
            var grantId = input.Id ?? input.GrantId;
            if (!string.IsNullOrEmpty(grantId))
            {
                await identity.RevokeAsOwner(brainId, grantId).WaitAsync(ct);
            }
            else if (!string.IsNullOrEmpty(input.AppId) && !string.IsNullOrEmpty(input.SemanticTypeId))
            {
                await RevokeMatchingGrantsAsync(brainId, input, identity, ct).ConfigureAwait(false);
            }

            return Results.NoContent();
        }
        catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
    }

    private static async Task RevokeMatchingGrantsAsync(string brainId, RevokeGrant input, IIdentityClient identity, CancellationToken ct)
    {
        var matching = (await identity.ListGrants(brainId).WaitAsync(ct))
            .Where(g => !g.Revoked
                && string.Equals(g.AppId, input.AppId, StringComparison.Ordinal)
                && string.Equals(g.SemanticTypeId, input.SemanticTypeId, StringComparison.Ordinal)
                && g.Mode == input.Mode)
            .ToArray();
        foreach (var grant in matching) { await identity.RevokeAsOwner(brainId, grant.Id).WaitAsync(ct); }
    }

    internal static async Task<IResult> CreateBrainAsync(
        HttpContext http, [FromServices] IIdentityClient identity, [FromServices] BrainBirths births, CancellationToken ct)
    {
        var principal = http.User.FindFirstValue(PrincipalClaim);
        var account = http.User.FindFirstValue(SessionClaims.Account);
        if (http.User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(principal) || string.IsNullOrEmpty(account))
        {
            return Results.Unauthorized();
        }

        var owner = await identity.ReadAccount(account).WaitAsync(ct);
        if (owner?.OwnerPrincipalId != principal) { return Results.StatusCode(StatusCodes.Status403Forbidden); }

        var operationId = http.Request.Headers["Idempotency-Key"].FirstOrDefault() ?? Guid.NewGuid().ToString("N");
        if (operationId.Length > 200) { return Error(StatusCodes.Status400BadRequest, "Idempotency-Key is too long."); }

        var created = await births.Born(await identity.CreateBrain(account, principal, operationId, owner.Name, BrainKind.Personal).WaitAsync(ct));
        return Results.Ok(created);
    }

    private static async Task<IResult> BrainsAsync(
        HttpContext http, [FromServices] IIdentityClient identity, IOptions<AuthOptions> auth, CancellationToken ct)
    {
        var caller = AccountSession.ResolveCaller(http, auth.Value);
        if (caller?.For is not { } person) { return Results.Unauthorized(); }

        var brains = await identity.BrainsOf(person.Principal).WaitAsync(ct);
        var defaultProvision = await identity.CompleteRegistration(person.Principal).WaitAsync(ct);
        var canonicalPersonalId = defaultProvision?.Member.BrainId ?? caller.Brain.Value;
        var personalBrains = brains.Where(b => b.Kind == BrainKind.Personal).ToArray();
        var chosenPersonal = personalBrains.FirstOrDefault(b => string.Equals(b.Id, canonicalPersonalId, StringComparison.Ordinal))
            ?? personalBrains.FirstOrDefault(b => string.Equals(b.Id, caller.Brain.Value, StringComparison.Ordinal))
            ?? personalBrains.FirstOrDefault();

        var projected = new List<BrainView>();
        if (chosenPersonal is not null) { projected.Add(new BrainView(chosenPersonal.Id, chosenPersonal.Kind.ToString())); }
        foreach (var circle in brains.Where(b => b.Kind != BrainKind.Personal))
        {
            projected.Add(new BrainView(circle.Id, circle.Kind.ToString()));
        }

        return Results.Ok(projected);
    }

    private static IResult Error(int statusCode, string message)
        => Results.Json(new IdentityErrorPayload(message), IdentityJsonContext.Default.IdentityErrorPayload, statusCode: statusCode);
}
