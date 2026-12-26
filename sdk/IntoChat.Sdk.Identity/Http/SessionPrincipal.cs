using System.Security.Claims;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;

namespace IntoChat.Sdk.Identity.Http;

public static class SessionPrincipal
{
    public const string SessionIdClaim = "sid";

    public static ClaimsPrincipal Create(SessionRequest request, SessionIssued issued, string authenticationType)
    {
        SessionClaims.Validate(request);
        ArgumentNullException.ThrowIfNull(issued);
        ArgumentException.ThrowIfNullOrWhiteSpace(authenticationType);
        var claims = SessionClaims.Of(request.Member).Select(pair => new Claim(pair.Key, pair.Value)).ToList();
        claims.Add(new Claim(SessionIdClaim, issued.SessionId));
        claims.AddRange(request.Claims
            .Where(pair => !string.Equals(pair.Key, SessionIdClaim, StringComparison.Ordinal))
            .Select(pair => new Claim(pair.Key, pair.Value)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType, SessionClaims.Principal, SessionClaims.Role));
    }

    public static string? PrincipalId(ClaimsPrincipal? user)
        => user?.Identity?.IsAuthenticated == true && user.FindFirst(SessionClaims.Principal)?.Value is { Length: > 0 } principal ? principal : null;

    public static string? SessionId(ClaimsPrincipal? user) => user?.FindFirst(SessionIdClaim)?.Value;
}
