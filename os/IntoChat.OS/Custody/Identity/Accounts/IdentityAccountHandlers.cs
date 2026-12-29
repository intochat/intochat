using System.Security.Claims;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Identity.Accounts;

internal static partial class IdentityEndpoints
{
    private static async Task<IResult> SelectBrainAsync(
        BrainSelection input, HttpContext http, [FromServices] IIdentityClient identity, CancellationToken ct)
    {
        var principal = http.User.FindFirstValue(PrincipalClaim);
        if (http.User.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(principal)) { return Results.Unauthorized(); }
        if (string.IsNullOrWhiteSpace(input.AccountId) || !BrainId.IsValid(input.BrainId)) { return Results.BadRequest(); }

        var member = await identity.Membership(new BrainId(input.BrainId).Value, principal).WaitAsync(ct);
        return member is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : await IssueSessionAsync(member, http, CarriedClaims(http));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest input, HttpContext http, [FromServices] PrincipalPasswords passwords, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(input.PrincipalId)) { return Results.Unauthorized(); }
        var member = await passwords.Authenticate(input.PrincipalId, input.Password ?? "").WaitAsync(ct);
        if (member is null) { return Results.Unauthorized(); }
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
            var member = await passwords.Register(input.PrincipalId, input.Password ?? "", input.DisplayName ?? input.PrincipalId).WaitAsync(ct);
            return await IssueSessionAsync(member, http);
        }
        catch (ArgumentException error) { return Error(StatusCodes.Status400BadRequest, error.Message); }
        catch (InvalidOperationException error) { return Error(StatusCodes.Status409Conflict, error.Message); }
    }

    private static Task<IResult> ClaimAsync(
        ClaimBrainRequest input, HttpContext http, [FromServices] PrincipalPasswords passwords,
        IOptions<AuthOptions> auth, IOptions<IdentityHostOptions> identityOptions, CancellationToken ct)
        => Task.FromResult(Results.StatusCode(StatusCodes.Status410Gone));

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
