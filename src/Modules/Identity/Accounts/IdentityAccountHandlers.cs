using System.Security.Claims;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal static partial class IdentityEndpoints
{
    private static async Task<IResult> SelectBrainAsync(
        BrainSelection input, HttpContext http, [FromServices] IIdentityClient identity, CancellationToken ct)
    {
        var principal = http.User.FindFirstValue(PrincipalClaim);
        if (http.User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(principal)) { return Results.Unauthorized(); }
        if (string.IsNullOrWhiteSpace(input.AccountId) || !BrainScope.IsValidId(input.BrainId)) { return Results.BadRequest(); }

        var member = await identity.Membership(BrainScope.Create(input.AccountId, input.BrainId).Id, principal).WaitAsync(ct);
        return member is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : await IssueSessionAsync(member, http, CarriedClaims(http));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest input, HttpContext http, [FromServices] PrincipalPasswords passwords, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.PrincipalId)) { return Results.Unauthorized(); }
        var member = await passwords.Authenticate(input.PrincipalId, input.Password ?? "").WaitAsync(ct);
        if (member is null) { return Results.Unauthorized(); }

        var claimService = http.RequestServices.GetService<BrainClaimService>();
        if (claimService is not null && await claimService.TryClaimFromSessionAsync(http, member.PrincipalId, member.DisplayName, ct) is { } claimed)
        {
            member = claimed;
        }

        return await IssueSessionAsync(member, http);
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest input, HttpContext http, [FromServices] PrincipalPasswords passwords,
        IOptions<AuthOptions> auth, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.PrincipalId)) { return Error(StatusCodes.Status400BadRequest, "Username is required."); }
        if (!string.IsNullOrEmpty(auth.Value.Username) && string.Equals(input.PrincipalId, auth.Value.Username, StringComparison.OrdinalIgnoreCase))
        {
            return Error(StatusCodes.Status409Conflict, "This username is reserved.");
        }

        try
        {
            var claimService = http.RequestServices.GetService<BrainClaimService>();
            var ephemeralBrainId = claimService?.ActiveEphemeralBrainId(http);
            var member = ephemeralBrainId is not null
                ? await passwords.RegisterAndClaim(input.PrincipalId, input.Password ?? "", input.DisplayName ?? input.PrincipalId, ephemeralBrainId, claimService!, ct)
                : await passwords.Register(input.PrincipalId, input.Password ?? "", input.DisplayName ?? input.PrincipalId).WaitAsync(ct);
            return await IssueSessionAsync(member, http);
        }
        catch (ArgumentException error) { return Error(StatusCodes.Status400BadRequest, error.Message); }
        catch (InvalidOperationException error) { return Error(StatusCodes.Status409Conflict, error.Message); }
    }

    private static async Task<IResult> ClaimAsync(
        ClaimBrainRequest input, HttpContext http, [FromServices] PrincipalPasswords passwords,
        IOptions<AuthOptions> auth, IOptions<IdentityHostOptions> identityOptions, CancellationToken ct)
    {
        var claimService = http.RequestServices.GetService<BrainClaimService>();
        if (claimService is null) { return Results.StatusCode(StatusCodes.Status503ServiceUnavailable); }
        var ephemeralBrainId = claimService.ActiveEphemeralBrainId(http);
        if (ephemeralBrainId is null)
        {
            return Results.Json(new IdentityCodeErrorPayload("NO_EPHEMERAL_BRAIN", "No active ephemeral brain is bound to this session."),
                IdentityJsonContext.Default.IdentityCodeErrorPayload, statusCode: StatusCodes.Status409Conflict);
        }

        if (!identityOptions.Value.BuiltInPasswordEndpoints) { return Error(StatusCodes.Status400BadRequest, "Use external sign-in to claim this workspace."); }
        if (string.IsNullOrWhiteSpace(input.PrincipalId)) { return Error(StatusCodes.Status400BadRequest, "Username is required."); }
        if (!string.IsNullOrEmpty(auth.Value.Username) && string.Equals(input.PrincipalId, auth.Value.Username, StringComparison.OrdinalIgnoreCase))
        {
            return Error(StatusCodes.Status409Conflict, "This username is reserved.");
        }

        return await ExecuteClaimAndIssueAsync(input, ephemeralBrainId, http, passwords, claimService, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> ExecuteClaimAndIssueAsync(
        ClaimBrainRequest input, string ephemeralBrainId, HttpContext http, PrincipalPasswords passwords, BrainClaimService claimService, CancellationToken ct)
    {
        try
        {
            var member = await ResolveClaimMemberAsync(input, ephemeralBrainId, http, passwords, claimService, ct).ConfigureAwait(false);
            if (member is null) { return Results.Unauthorized(); }

            await http.RequestServices.GetRequiredService<ISessionIssuer>().IssueAsync(http, SessionFor(member, null), http.RequestAborted);
            var snapshot = SnapshotFor(http, member.BrainId, member.PrincipalId);
            return Results.Json(
                new IdentityClaimResponse(member.PrincipalId, member.AccountId, member.BrainId, member.DisplayName, true, FormatResidency(snapshot)),
                IdentityJsonContext.Default.IdentityClaimResponse);
        }
        catch (ArgumentException error) { return Error(StatusCodes.Status400BadRequest, error.Message); }
        catch (InvalidOperationException error) { return Error(StatusCodes.Status409Conflict, error.Message); }
        catch (UnauthorizedAccessException error) { return Error(StatusCodes.Status403Forbidden, error.Message); }
    }

    private static async Task<Member?> ResolveClaimMemberAsync(
        ClaimBrainRequest input, string ephemeralBrainId, HttpContext http, PrincipalPasswords passwords, BrainClaimService claimService, CancellationToken ct)
    {
        if (string.Equals(input.Mode, "login", StringComparison.OrdinalIgnoreCase))
        {
            var existing = await passwords.Authenticate(input.PrincipalId, input.Password ?? "").WaitAsync(ct);
            return existing is null ? null : await claimService.ClaimAsync(ephemeralBrainId, existing.PrincipalId, existing.DisplayName, ct);
        }

        if (!NetworkSignInGuard.Configured(http.RequestServices).OpenRegistration)
        {
            throw new UnauthorizedAccessException("Self-registration is closed on this listener.");
        }

        return await passwords.RegisterAndClaim(input.PrincipalId, input.Password ?? "", input.DisplayName ?? input.PrincipalId, ephemeralBrainId, claimService, ct);
    }

    private static async Task<IResult> IssueSessionAsync(Member member, HttpContext http, IReadOnlyCollection<Claim>? carried = null)
    {
        await http.RequestServices.GetRequiredService<ISessionIssuer>()
            .IssueAsync(http, SessionFor(member, carried), http.RequestAborted);
        return Results.Ok(member);
    }

    private static SessionRequest SessionFor(Member member, IReadOnlyCollection<Claim>? carried) => new()
    {
        Member = member,
        Claims = carried is null
            ? new Dictionary<string, string>()
            : carried.Where(claim => !SessionClaims.IsIdentityOwned(claim.Type)).GroupBy(claim => claim.Type, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Last().Value, StringComparer.Ordinal),
    };

    private static Claim[] CarriedClaims(HttpContext http)
        => [.. http.User.Claims.Where(claim => !SessionClaims.IsIdentityOwned(claim.Type) && claim.Type != SessionPrincipal.SessionIdClaim)
            .Select(claim => new Claim(claim.Type, claim.Value, claim.ValueType))];
}
