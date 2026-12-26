using System.Buffers.Text;
using System.Security.Claims;
using System.Security.Cryptography;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Distributed;

namespace IntoChat.Identity.Accounts;

public sealed record WebViewTicketRequest(string Target);

public sealed record WebViewTicketResponse(string EnterUrl);

public static class WebViewTicketEndpoints
{
    public const string MintPath = "/auth/webview-ticket";
    public const string EnterPath = "/auth/webview-enter";

    public static void Map(IEndpointRouteBuilder routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        _ = routes.MapPost(MintPath, HandleMintAsync);
        _ = routes.MapGet(EnterPath, HandleEnterAsync).AllowAnonymous();
    }

    private static async Task<IResult> HandleMintAsync(
        HttpContext http,
        WebViewTicketRequest request,
        ICallerAmbient callers,
        WebViewTickets tickets)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!LocalTarget.IsSafe(request.Target))
        {
            return Results.BadRequest(new IdentityErrorPayload("Invalid target path. Must be a safe relative path starting with '/'."));
        }

        var principal = http.User.Identity?.IsAuthenticated == true
            ? http.User
            : callers.Current is { For: not null } caller
                ? AccountSession.SessionUser(caller)
                : null;

        if (principal is null)
        {
            return Results.Unauthorized();
        }

        var enterUrl = await tickets.IssueAsync(principal, request.Target, http.RequestAborted).ConfigureAwait(false);
        return Results.Ok(new WebViewTicketResponse(enterUrl));
    }

    private static async Task<IResult> HandleEnterAsync(
        HttpContext http,
        string? ticket,
        WebViewTickets tickets)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return Results.Unauthorized();
        }

        var redeemed = await tickets.RedeemAsync(ticket, http.RequestAborted).ConfigureAwait(false);
        if (redeemed is null)
        {
            return Results.Unauthorized();
        }

        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            redeemed.Principal,
            redeemed.Properties).ConfigureAwait(false);

        return Results.LocalRedirect(redeemed.Properties.RedirectUri!);
    }
}

public sealed class WebViewTickets(IDistributedCache cache, TimeProvider? clock = null)
{
    private static readonly TimeSpan TicketTtl = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CookieLifetime = TimeSpan.FromHours(12);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<string> IssueAsync(ClaimsPrincipal principal, string relativePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (!LocalTarget.IsSafe(relativePath))
        {
            throw new ArgumentException("Invalid target path. Must be a safe relative path starting with '/'.", nameof(relativePath));
        }

        var cookiePrincipal = string.Equals(principal.Identity?.AuthenticationType, CookieAuthenticationDefaults.AuthenticationScheme, StringComparison.Ordinal)
            ? principal
            : new ClaimsPrincipal(new ClaimsIdentity(principal.Claims, CookieAuthenticationDefaults.AuthenticationScheme));

        var properties = new AuthenticationProperties
        {
            RedirectUri = relativePath,
            ExpiresUtc = _clock.GetUtcNow() + CookieLifetime,
            IsPersistent = false,
        };

        var authTicket = new AuthenticationTicket(cookiePrincipal, properties, CookieAuthenticationDefaults.AuthenticationScheme);
        var payload = TicketSerializer.Default.Serialize(authTicket);

        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        var token = Base64Url.EncodeToString(bytes);

        await cache.SetAsync(
            $"wv:{token}",
            payload,
            new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TicketTtl },
            ct).ConfigureAwait(false);

        return $"{WebViewTicketEndpoints.EnterPath}?ticket={token}";
    }

    internal async Task<AuthenticationTicket?> RedeemAsync(string token, CancellationToken ct = default)
    {
        var key = $"wv:{token}";
        var payload = await cache.GetAsync(key, ct).ConfigureAwait(false);
        if (payload is null)
        {
            return null;
        }

        await cache.RemoveAsync(key, ct).ConfigureAwait(false);
        var ticket = TicketSerializer.Default.Deserialize(payload);
        return ticket is not null && LocalTarget.IsSafe(ticket.Properties.RedirectUri) ? ticket : null;
    }
}
