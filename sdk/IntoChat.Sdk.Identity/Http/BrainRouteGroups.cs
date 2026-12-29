using IntoChat.Access;
using IntoChat.Capabilities;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Sdk.Identity.Http;

public static class BrainRouteGroups
{
    private const string MemberKey = "db.http.member";

    public sealed class GuestBrainDoor
    {
        public static readonly GuestBrainDoor Instance = new();
    }

    public sealed class GuestClosed
    {
        public static readonly GuestClosed Instance = new();
    }

    public static RouteGroupBuilder Brain(IEndpointRouteBuilder endpoints, string suffix = "", Func<HttpContext, ValueTask<IResult?>>? beforeAdmission = null)
    {
        var group = Session(endpoints, suffix);
        if (beforeAdmission is not null)
        {
            group.AddEndpointFilter(async (context, next) =>
                await beforeAdmission(context.HttpContext).ConfigureAwait(false) is { } refused
                    ? refused
                    : await next(context).ConfigureAwait(false));
        }
        group.AddEndpointFilter(RequireMembership);
        group.WithMetadata(GuestBrainDoor.Instance);
        return group;
    }

    public static RouteGroupBuilder Session(IEndpointRouteBuilder endpoints, string suffix = "")
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentNullException.ThrowIfNull(suffix);
        var group = endpoints.MapGroup("/brains/{brainId}" + suffix);
        group.AddEndpointFilter(async (context, next) =>
            BrainId.IsValid(context.HttpContext.Request.RouteValues["brainId"] as string) ? await next(context).ConfigureAwait(false) : Results.BadRequest());
        return group;
    }

    public static Member? MemberOf(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Items.TryGetValue(MemberKey, out var member) ? member as Member : null;
    }

    public static async ValueTask<IResult?> Decide(HttpContext http, string brainId)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (!TryReadCallerIdentity(http, out var principalId, out var accountId, out var denial)) { return denial; }
        if (string.IsNullOrWhiteSpace(brainId)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var resolvedAccount = await CheckMembershipAsync(http, principalId, accountId, brainId).ConfigureAwait(false);
        if (resolvedAccount is null) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (http.RequestServices.GetService<IBrainRouteInitializer>() is { } initializer)
        {
            await initializer.InitializeAsync(resolvedAccount, brainId, http.RequestAborted).ConfigureAwait(false);
        }
        return null;
    }

    public static Caller? Stood(HttpContext http, string brainId, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(http);
        return Stood(http, HttpCaller.Current(http), brainId, presentEdgeApp);
    }

    public static Caller? Stood(HttpContext http, Caller? caller, string brainId, bool presentEdgeApp = false)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (caller is null || !string.Equals(caller.Brain.Value, brainId, StringComparison.Ordinal)) { return null; }
        return http.RequestServices.GetService<CallerAuthority>()?.Stand(caller, StandingOf(caller, MemberOf(http)), presentEdgeApp);
    }

    public static Standing StandingOf(Caller caller, Member? member)
    {
        ArgumentNullException.ThrowIfNull(caller);
        if (member is null || caller.For is not { } person || !string.Equals(member.PrincipalId, person.Principal, StringComparison.Ordinal))
        {
            return Standing.None;
        }
        if (CallerRules.IsGuest(caller)) { return Standing.Guest; }
        return member.Role switch
        {
            MemberRole.Owner => Standing.Owner,
            MemberRole.Member => Standing.Member,
            _ => Standing.None,
        };
    }

    private static bool TryReadCallerIdentity(HttpContext http, out string principalId, out string accountId, out IResult? denial)
    {
        if (HttpCaller.Current(http) is { } caller)
        {
            if (caller.For is not { } person) { principalId = ""; accountId = ""; denial = Results.StatusCode(StatusCodes.Status403Forbidden); return false; }
            principalId = person.Principal;
            accountId = person.Account;
            denial = null;
            return true;
        }
        if (SessionPrincipal.PrincipalId(http.User) is { } principal)
        {
            principalId = principal;
            accountId = http.User.FindFirst(SessionClaims.Account)?.Value ?? principal;
            denial = null;
            return true;
        }
        principalId = "";
        accountId = "";
        denial = Results.Unauthorized();
        return false;
    }

    private static async ValueTask<string?> CheckMembershipAsync(HttpContext http, string principalId, string accountId, string brainId)
    {
        if (http.RequestServices.GetService<IBrainAccess>() is { } access)
        {
            if (await access.MemberAsync(principalId, accountId, brainId, http.RequestAborted).ConfigureAwait(false) is not { } admitted) { return null; }
            http.Items[MemberKey] = admitted;
            return accountId;
        }
        var identity = http.RequestServices.GetKeyedService<IIdentity>("identity@1");
        if (identity is null) { return null; }
        var member = await identity.Membership(brainId, principalId, http.RequestAborted).ConfigureAwait(false);
        if (member is null) { return null; }
        http.Items[MemberKey] = member;
        return !string.IsNullOrWhiteSpace(member.AccountId) ? member.AccountId : accountId;
    }

    private static async ValueTask<object?> RequireMembership(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var brainId = http.Request.RouteValues["brainId"] as string;
        if (string.IsNullOrWhiteSpace(brainId)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        if (await Decide(http, brainId).ConfigureAwait(false) is { } denied) { return denied; }
        using (Stood(http, brainId) is { } stood ? http.RequestServices.GetService<CallerAuthority>()?.Enter(stood) : null)
        {
            return await next(context).ConfigureAwait(false);
        }
    }
}
