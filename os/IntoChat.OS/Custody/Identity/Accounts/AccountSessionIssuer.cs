using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Capabilities.Identity;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Identity.Accounts;

internal sealed class AccountSessionIssuer(IServiceProvider services, ILogger<AccountSessionIssuer> logger, TimeProvider? clock = null) : ISessionIssuer
{
    private readonly ILogger _logger = logger;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SessionIssued> IssueAsync(HttpContext http, SessionRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(request);
        SessionClaims.Validate(request);
        var issued = services.GetService<IIdentitySessionPort>() is { } sessionPort
            ? await AsKernel(() => sessionPort.Issue(request, cancellationToken)).ConfigureAwait(false)
            : new SessionIssued(Guid.NewGuid().ToString("N"), Expires(request));
        var principal = SessionPrincipal.Create(request, issued, CookieAuthenticationDefaults.AuthenticationScheme);
        await http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal,
            new AuthenticationProperties { ExpiresUtc = issued.ExpiresAt, IsPersistent = request.Lifetime is not null }).ConfigureAwait(false);
        return issued;
    }

    public async Task EndAsync(HttpContext http, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (SessionPrincipal.SessionId(http.User) is { Length: > 0 } sid
            && services.GetService<IIdentitySessionPort>() is { } sessionPort)
        {
            try { await AsKernel(() => sessionPort.End(sid, cancellationToken)).ConfigureAwait(false); }
            catch (UnauthorizedAccessException exception)
            {
                _logger.LogWarning(exception, "Failed to revoke identity session {SessionId} during sign-out.", sid);
            }
        }

        await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme).ConfigureAwait(false);
    }

    private async Task<T> AsKernel<T>(Func<Task<T>> call)
    {
        using var _ = services.GetService<CallerAuthority>() is { } edge ? edge.Enter(edge.Kernel(BrainId.Kernel)) : null;
        return await call().ConfigureAwait(false);
    }

    private async Task AsKernel(Func<Task> call)
    {
        using var _ = services.GetService<CallerAuthority>() is { } edge ? edge.Enter(edge.Kernel(BrainId.Kernel)) : null;
        await call().ConfigureAwait(false);
    }

    private DateTimeOffset Expires(SessionRequest request)
        => _clock.GetUtcNow() + (request.Lifetime is { } lifetime && lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromDays(14));
}
