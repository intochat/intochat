using System.Security.Claims;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Runtime.Http;
using IntoChat.OS.Boot.Contracts;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.External;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.Identity.Accounts;

internal static partial class IdentityEndpoints
{
    private static IResult Capabilities(HttpContext http, IOptions<AuthOptions> auth, IOptions<IdentityHostOptions> identityOptions)
    {
        var passwordLogin = identityOptions.Value.BuiltInPasswordEndpoints;
        var selfRegister = passwordLogin && NetworkSignInGuard.Configured(http.RequestServices).OpenRegistration;
        var googleSignIn = GoogleOAuthSignIn.IsConfigured(auth.Value);
        var basicBootstrap = AccountSession.BasicCredential.FromOptions(auth.Value) is not null;
        return Results.Json(
            new AuthCapabilitiesPayload(passwordLogin, selfRegister, googleSignIn, basicBootstrap),
            IdentityJsonContext.Default.AuthCapabilitiesPayload);
    }

    private static async Task<IResult> Session(HttpContext http, IOptions<AuthOptions> auth, [FromServices] ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var caller = AccountSession.ResolveCaller(http, auth.Value);
        if (caller?.For is not { } person) { return Results.NoContent(); }

        var snapshot = SnapshotFor(http, caller.Brain.Value, person.Principal);
        var isGuest = GuestSurface.Is(caller) || snapshot.IsEphemeral;
        var member = isGuest ? null : await TryLookupMemberAsync(http, caller.Brain.Value, person.Principal, loggerFactory, ct).ConfigureAwait(false);
        return Results.Json(BuildSessionResponse(http, caller, person, member, isGuest, snapshot), IdentityJsonContext.Default.IdentitySessionResponse);
    }

    private static async Task<Member?> TryLookupMemberAsync(
        HttpContext http, string brainId, string principalId, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (http.RequestServices?.GetService<IIdentityClient>() is not { } identity) { return null; }
        try
        {
            return await identity.Membership(brainId, principalId).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            loggerFactory.CreateLogger(typeof(IdentityEndpoints))
                .LogDebug(ex, "Membership lookup skipped for session read on brain '{BrainId}'.", brainId);
            return null;
        }
    }

    private static IdentitySessionResponse BuildSessionResponse(
        HttpContext http, Caller caller, Actor.Person person, Member? member, bool isGuest, BrainResidencySnapshot snapshot)
    {
        var claimName = http.User.FindFirstValue(ExternalSignIn.DisplayNameClaim);
        var displayName = !string.IsNullOrWhiteSpace(member?.DisplayName)
            ? member.DisplayName
            : !string.IsNullOrWhiteSpace(claimName) ? claimName : isGuest ? "Guest" : person.Principal;
        var config = http.RequestServices?.GetService<IConfiguration>();
        var topology = IntoChatOSNames.CanonicalTopology(config?[IntoChatOSNames.TopologyKey]);

        return new IdentitySessionResponse(
            person.Principal, person.Account, caller.Brain.Value,
            caller.Actor is Actor.App app ? app.Key : null, caller.Conversation, displayName,
            http.User.FindFirstValue(ExternalSignIn.EmailClaim),
            http.User.FindFirstValue(ExternalSignIn.PictureClaim),
            http.User.FindFirstValue(ExternalSignIn.AmrClaim),
            http.User.FindFirstValue(ExternalSignIn.IssuerClaim),
            topology, FormatResidency(snapshot));
    }

    private static IResult Residency(HttpContext http, IOptions<AuthOptions> auth)
    {
        var caller = AccountSession.ResolveCaller(http, auth.Value);
        if (caller?.For is not { } person) { return Results.NoContent(); }
        var snapshot = SnapshotFor(http, caller.Brain.Value, person.Principal);
        return Results.Json(
            new IdentityBrainResidencyResponse(
                caller.Brain.Value, snapshot.IsEphemeral, snapshot.TtlSeconds, snapshot.RemainingTurns,
                snapshot.MemoryUsedBytes, snapshot.MemoryLimitBytes, snapshot.OwnerPrincipalId),
            IdentityJsonContext.Default.IdentityBrainResidencyResponse);
    }

    private static BrainResidencySnapshot SnapshotFor(HttpContext http, string brainId, string principalId)
    {
        var registry = http.RequestServices?.GetService<IBrainResidencyRegistry>();
        if (registry is not null)
        {
            var snap = registry.GetSnapshot(brainId);
            return !snap.IsEphemeral && snap.OwnerPrincipalId is null && !GuestSurface.IsGuestPrincipal(principalId)
                ? snap with { OwnerPrincipalId = principalId }
                : snap;
        }

        var storage = http.RequestServices?.GetService<IBrainResidencyStorage>();
        return BrainResidencySnapshot.Persistent(
            ownerPrincipalId: GuestSurface.IsGuestPrincipal(principalId) ? null : principalId,
            memoryUsedBytes: storage?.GetMemoryUsedBytes(brainId) ?? 0);
    }

    private static IdentityResidencyPayload FormatResidency(BrainResidencySnapshot snapshot) => new(
        snapshot.IsEphemeral, snapshot.TtlSeconds, snapshot.RemainingTurns,
        snapshot.MemoryUsedBytes, snapshot.MemoryLimitBytes, snapshot.OwnerPrincipalId);

    private static IResult ExchangeLocalPresence(LocalPresenceRequest input, HttpContext http, IOptions<AuthOptions> auth)
    {
        if (auth.Value.Posture != IdentityPosture.Open
            || !PresenceProofValidator.IsSameOriginRequest(http.Request)
            || http.RequestServices.GetService<IPresenceProof>() is not { } proof
            || !proof.MatchesHeader(input.Token))
        {
            return Results.Unauthorized();
        }

        http.Response.Cookies.Append(
            PresenceProof.CookieName, proof.IssueCookieValue(),
            new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Secure = http.Request.IsHttps, Path = "/", IsEssential = true });
        return Results.Json(new IdentityOkResponse(true), IdentityJsonContext.Default.IdentityOkResponse);
    }

    private static async Task<IResult> LogoutAsync(HttpContext http, [FromServices] ISessionIssuer issuer)
    {
        http.Response.Cookies.Delete(PresenceProof.CookieName, new CookieOptions { Path = "/", SameSite = SameSiteMode.Strict });
        await issuer.EndAsync(http);
        return Results.NoContent();
    }

    internal sealed record LocalPresenceRequest(string? Token = null);
    internal sealed record LoginRequest(string PrincipalId, string? Password = null);
    internal sealed record BrainSelection(string AccountId, string BrainId);
    internal sealed record RegisterRequest(string PrincipalId, string? Password = null, string? DisplayName = null);
    internal sealed record ClaimBrainRequest(string PrincipalId, string? Password = null, string? DisplayName = null, string? Mode = null);
    internal sealed record RevokeGrant(string? Id = null, string? GrantId = null, string? AppId = null, string? SemanticTypeId = null, GrantMode Mode = GrantMode.Always);
    internal sealed record BrainView(string Id, string Kind);
    internal sealed record IdentityCodeErrorPayload(string Code, string Error);
    internal sealed record IdentityOkResponse(bool Ok);
    internal sealed record IdentityResidencyPayload(bool IsEphemeral, long? TtlSeconds, int? RemainingTurns, long MemoryUsedBytes, long? MemoryLimitBytes, string? OwnerPrincipalId);
    internal sealed record IdentityClaimResponse(string PrincipalId, string AccountId, string BrainId, string DisplayName, bool Claimed, IdentityResidencyPayload Residency);
    internal sealed record IdentitySessionResponse(
        string PrincipalId, string AccountId, string BrainId, string? AppId, string? ConversationId, string DisplayName,
        string? Email, string? AvatarUrl, string? Amr, string? Idp, string? Topology, IdentityResidencyPayload Residency);
    internal sealed record IdentityBrainResidencyResponse(
        string BrainId, bool IsEphemeral, long? TtlSeconds, int? RemainingTurns, long MemoryUsedBytes, long? MemoryLimitBytes, string? OwnerPrincipalId);
}
