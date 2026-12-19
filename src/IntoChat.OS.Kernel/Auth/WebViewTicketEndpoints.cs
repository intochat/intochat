using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Kernel.Mcp;
using IntoChat.OS.Modules.Identity.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Auth;

public static class WebViewTicketEndpoints
{
    public const string MintPath = "/auth/webview-ticket";
    public const string EnterPath = "/auth/webview-enter";
    private static readonly TimeSpan SessionCookieLifetime = TimeSpan.FromHours(12);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        _ = endpoints.MapPost(MintPath, HandleMintAsync);
        _ = endpoints.MapGet(EnterPath, HandleEnterAsync).AllowAnonymous();
    }

    private static async Task<IResult> HandleMintAsync(HttpContext http, IOptions<AuthOptions> authOptions, WebViewTickets tickets)
    {
        http.Response.Headers.CacheControl = "no-store";
        var (target, error) = await ReadTargetPathAsync(http.Request).ConfigureAwait(false);
        if (error is not null) { return error; }
        if (!LocalTarget.IsSafe(target))
        {
            return Results.BadRequest(new ApiErrorResponse("Invalid target path. Must be a safe relative path starting with '/'."));
        }

        var principal = ResolveCookiePrincipal(http, authOptions.Value);
        return principal is null ? Results.Unauthorized() : Results.Ok(new WebViewTicketResponse(tickets.Issue(principal, target!)));
    }

    private static async Task<(string? Target, IResult? Error)> ReadTargetPathAsync(HttpRequest request)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: request.HttpContext.RequestAborted);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("target", out var targetProp)
                || targetProp.ValueKind != JsonValueKind.String)
            {
                return (null, Results.BadRequest(new ApiErrorResponse("Request body must be a JSON object with a string 'target' property.")));
            }

            return (targetProp.GetString(), null);
        }
        catch (JsonException) { return (null, Results.BadRequest(new ApiErrorResponse("Invalid JSON body."))); }
    }

    private static async Task<IResult> HandleEnterAsync(HttpContext http, WebViewTickets tickets)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["Referrer-Policy"] = "no-referrer";
        var token = http.Request.Query["ticket"].ToString();
        if (string.IsNullOrWhiteSpace(token)) { return Results.Unauthorized(); }
        var now = (http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System).GetUtcNow();
        if (!tickets.TryRedeem(token, now, out var entry)) { return Results.Unauthorized(); }
        await http.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme, entry.Principal,
            new AuthenticationProperties { ExpiresUtc = now + SessionCookieLifetime, IsPersistent = false });
        return Results.LocalRedirect(entry.Target);
    }

    private static ClaimsPrincipal? ResolveCookiePrincipal(HttpContext http, AuthOptions options)
    {
        if (http.User.Identity?.IsAuthenticated == true)
        {
            return new ClaimsPrincipal(new ClaimsIdentity(http.User.Claims, CookieAuthenticationDefaults.AuthenticationScheme));
        }

        var caller = AccountSession.ResolveCaller(http, options);
        return caller?.For is null
            ? null
            : new ClaimsPrincipal(new ClaimsIdentity(AccountSession.SessionUser(caller).Claims, CookieAuthenticationDefaults.AuthenticationScheme));
    }
}

public sealed class WebViewTickets(TimeProvider? clock = null)
{
    private static readonly TimeSpan TicketTtl = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, WebViewTicket> _tickets = new(StringComparer.Ordinal);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    internal sealed record WebViewTicket(ClaimsPrincipal Principal, string Target, DateTimeOffset ExpiresAt);

    public string Issue(ClaimsPrincipal principal, string relativePath)
    {
        ArgumentNullException.ThrowIfNull(principal);
        if (!LocalTarget.IsSafe(relativePath))
        {
            throw new ArgumentException("Invalid target path. Must be a safe relative path starting with '/'.", nameof(relativePath));
        }

        var cookiePrincipal = string.Equals(principal.Identity?.AuthenticationType, CookieAuthenticationDefaults.AuthenticationScheme, StringComparison.Ordinal)
            ? principal
            : new ClaimsPrincipal(new ClaimsIdentity(principal.Claims, CookieAuthenticationDefaults.AuthenticationScheme));
        var now = _clock.GetUtcNow();
        PruneExpired(now);
        var token = CreateBase64UrlToken();
        _tickets[token] = new WebViewTicket(cookiePrincipal, relativePath, now + TicketTtl);
        return $"{WebViewTicketEndpoints.EnterPath}?ticket={Uri.EscapeDataString(token)}";
    }

    internal bool TryRedeem(string token, DateTimeOffset now, [NotNullWhen(true)] out WebViewTicket? entry)
    {
        if (!_tickets.TryRemove(token, out entry)) { return false; }
        if (entry.ExpiresAt <= now || !LocalTarget.IsSafe(entry.Target)) { entry = null; return false; }
        return true;
    }

    private static string CreateBase64UrlToken()
    {
        Span<byte> bytes = stackalloc byte[32];
        RandomNumberGenerator.Fill(bytes);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private void PruneExpired(DateTimeOffset now)
    {
        foreach (var pair in _tickets)
        {
            if (pair.Value.ExpiresAt <= now) { _ = _tickets.TryRemove(pair.Key, out _); }
        }
    }
}
