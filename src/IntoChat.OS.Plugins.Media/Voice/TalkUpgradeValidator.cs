using DigitalBrain.Access;
using DigitalBrain.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class TalkUpgradeValidator
{
    private static readonly string[] ForbiddenQueryAuthParameters = ["access_token", "token", "authorization", "bearer"];

    internal static bool HasForbiddenQueryAuthToken(IQueryCollection query)
        => ForbiddenQueryAuthParameters.Any(query.ContainsKey);

    internal static bool IsOriginAllowed(HttpRequest request, KernelCorsOptions? cors)
    {
        var origins = request.Headers.Origin;
        if (origins.Count == 0) { return true; }
        if (origins.Count > 1) { return false; }

        var rawOrigin = origins[0];
        if (string.IsNullOrWhiteSpace(rawOrigin)) { return true; }
        var normalized = NormalizeOrigin(rawOrigin);
        if (normalized is null) { return false; }

        if (request.HttpContext?.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true }
            && string.Equals(normalized, "http://localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var ownOrigin = request.Host.HasValue ? NormalizeOrigin($"{request.Scheme}://{request.Host.Value}") : null;
        if (ownOrigin is not null && string.Equals(normalized, ownOrigin, StringComparison.OrdinalIgnoreCase)) { return true; }

        var configuredOrigin = !string.IsNullOrWhiteSpace(cors?.AllowedOrigin) ? NormalizeOrigin(cors.AllowedOrigin) : null;
        return configuredOrigin is not null && string.Equals(normalized, configuredOrigin, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryValidateUpgradeRequest(
        HttpContext http,
        out ConversationId conversationId,
        out Caller? caller,
        out IDisposable? ticketCallerScope)
    {
        conversationId = default;
        caller = null;
        ticketCallerScope = null;

        if (!http.WebSockets.IsWebSocketRequest) { http.Response.StatusCode = StatusCodes.Status400BadRequest; return false; }
        if (HasForbiddenQueryAuthToken(http.Request.Query)) { http.Response.StatusCode = StatusCodes.Status401Unauthorized; return false; }

        var cors = http.RequestServices.GetService<IOptions<KernelCorsOptions>>()?.Value;
        if (!IsOriginAllowed(http.Request, cors)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return false; }

        var rawConversation = http.Request.Query["conversation"].ToString();
        if (string.IsNullOrWhiteSpace(rawConversation) || !ConversationId.TryParse(rawConversation, out conversationId))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return false;
        }

        return TryResolveCaller(http, conversationId, out caller, out ticketCallerScope);
    }

    private static bool TryResolveCaller(
        HttpContext http, ConversationId conversationId, out Caller? caller, out IDisposable? ticketCallerScope)
    {
        caller = null;
        ticketCallerScope = null;
        var stampedCaller = AIModule.StampedCaller(http);
        var rawTicket = http.Request.Query["ticket"].ToString();

        if (!string.IsNullOrWhiteSpace(rawTicket))
        {
            if (!TryRedeemTicketCaller(http, conversationId, rawTicket, stampedCaller, out caller, out ticketCallerScope)) { return false; }
        }
        else if (stampedCaller is not null) { caller = stampedCaller; }
        else { http.Response.StatusCode = StatusCodes.Status401Unauthorized; return false; }

        if (caller is not null && caller.IsPersonInPerson(caller.Brain) && !GuestSurface.Is(caller) && BrainScope.IsValidId(caller.Brain.Value))
        {
            return true;
        }

        ticketCallerScope?.Dispose();
        ticketCallerScope = null;
        http.Response.StatusCode = StatusCodes.Status403Forbidden;
        return false;
    }

    private static bool TryRedeemTicketCaller(
        HttpContext http, ConversationId conversationId, string rawTicket, Caller? stampedCaller,
        out Caller? caller, out IDisposable? ticketCallerScope)
    {
        caller = null;
        ticketCallerScope = null;
        var ticketStore = http.RequestServices.GetService<TalkTicketStore>();
        if (ticketStore is null || !ticketStore.TryRedeem(rawTicket, conversationId, out var redeemed))
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return false;
        }
        if (stampedCaller is not null && !SamePrincipal(stampedCaller, redeemed))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return false;
        }
        caller = redeemed;
        if (stampedCaller is null) { ticketCallerScope = http.RequestServices.GetRequiredService<EdgeAuthority>().Enter(caller); }
        return true;
    }

    private static bool SamePrincipal(Caller left, Caller right)
        => left.Brain == right.Brain
            && string.Equals(left.For?.Principal, right.For?.Principal, StringComparison.Ordinal)
            && string.Equals(left.For?.Account, right.For?.Account, StringComparison.Ordinal);

    private static string? NormalizeOrigin(string raw)
    {
        if (!Uri.TryCreate(raw.Trim().TrimEnd('/'), UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath.Length > 1)
        {
            return null;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        return uri.IsDefaultPort ? $"{uri.Scheme.ToLowerInvariant()}://{host}" : $"{uri.Scheme.ToLowerInvariant()}://{host}:{uri.Port}";
    }
}
