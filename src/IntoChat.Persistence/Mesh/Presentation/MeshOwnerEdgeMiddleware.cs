using System.Security.Claims;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Capabilities.Mesh;
using IntoChat.Host.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.Mesh.Presentation;
using IntoChat.Modules.Identity.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Mesh.Presentation;

public static class MeshOwnerEdgeMiddleware
{
    private const string EdgeRoutePrefix = "/mesh/v1/edge";
    private const string ProbePath = "/brains/status";

    public static IApplicationBuilder UseMeshOwnerEdgeGateway(
        this IApplicationBuilder app,
        string prefix = MeshHttpEndpoints.DefaultPrefix,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        var edgePrefix = string.IsNullOrWhiteSpace(prefix) ? EdgeRoutePrefix : prefix.TrimEnd('/') + "/edge";
        var time = clock ?? app.ApplicationServices.GetService<TimeProvider>() ?? TimeProvider.System;
        return app.Use((context, next) => HandleGatewayTurnAsync(context, next, edgePrefix, time));
    }

    private static async Task HandleGatewayTurnAsync(
        HttpContext context,
        RequestDelegate next,
        string edgePrefix,
        TimeProvider time)
    {
        if (!context.Request.Path.StartsWithSegments(edgePrefix, out var remaining))
        {
            await next(context);
            return;
        }

        var normalizedPath = MeshOwnerEdgeEndpoints.NormalizePath(remaining.HasValue ? remaining.Value : string.Empty);
        if (normalizedPath is null)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("Invalid owner edge path.", context.RequestAborted);
            return;
        }

        if (IsProbeRequest(context.Request, normalizedPath))
        {
            await next(context);
            return;
        }

        var grant = await TryAuthorizeGatewayAsync(context, normalizedPath, time);
        if (grant is null)
        {
            return;
        }

        await StampOwnerAndDispatchAsync(context, next, grant, edgePrefix, normalizedPath);
    }

    private static bool IsProbeRequest(HttpRequest request, string normalizedPath)
        => string.Equals(normalizedPath, ProbePath, StringComparison.OrdinalIgnoreCase)
            || request.Query.ContainsKey("mesh_probe");

    private static async Task<PeerCapabilityGrant?> TryAuthorizeGatewayAsync(
        HttpContext context,
        string normalizedPath,
        TimeProvider time)
    {
        var verifier = context.RequestServices.GetService<CapabilityGrantVerifier>();
        if (verifier is null)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return null;
        }

        if (!MeshOwnerEdgeEndpoints.TryAuthorizeRequest(context, verifier, normalizedPath, time, out var grant, out var denial))
        {
            await denial!.ExecuteAsync(context);
            return null;
        }

        return grant;
    }

    private static async Task StampOwnerAndDispatchAsync(
        HttpContext context,
        RequestDelegate next,
        PeerCapabilityGrant grant,
        string edgePrefix,
        string normalizedPath)
    {
        var identity = context.RequestServices.GetService<IIdentityClient>();
        var ownerStamp = await BrainOwners.ResolveOrFallbackStampAsync(identity, new BrainId(grant.IssuerBrainId), context.RequestAborted);
        context.User = context.RequestServices.GetService<CallerAuthority>() is { } edgeAuthority
            ? AccountSession.SessionUser(ownerStamp.ToPersonCaller(edgeAuthority))
            : new ClaimsPrincipal(new ClaimsIdentity(
            [
                new Claim(SessionClaims.Principal, ownerStamp.PrincipalId),
                new Claim(SessionClaims.Account, ownerStamp.AccountId),
                new Claim(SessionClaims.Brain, ownerStamp.Brain.Value),
            ], "IntoChatOS.MeshOwnerEdge"));
        context.Items[Day0EphemeralBootstrap.MintedPrincipalItemKey] = context.User;

        context.Items[MeshOwnerEdgeEndpoints.EdgeDispatchedItemKey] = grant;
        var originalPath = context.Request.Path;
        var originalPathBase = context.Request.PathBase;
        context.Request.PathBase = originalPathBase.Add(edgePrefix);
        context.Request.Path = new PathString(normalizedPath);
        try
        {
            await next(context);
        }
        finally
        {
            context.Request.Path = originalPath;
            context.Request.PathBase = originalPathBase;
        }
    }

    public static RouteGroupBuilder MapBlindRelayWebSocket(
        this IEndpointRouteBuilder endpoints,
        string prefix = MeshHttpEndpoints.DefaultPrefix)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var group = endpoints.MapGroup(prefix.TrimEnd('/')).AllowAnonymous();
        _ = group.Map("/relay/ws", async (HttpContext http, BlindMeshRelay relay, CancellationToken ct) =>
        {
            if (!http.WebSockets.IsWebSocketRequest)
            {
                return Results.StatusCode(StatusCodes.Status426UpgradeRequired);
            }

            using var ws = await http.WebSockets.AcceptWebSocketAsync();
            await relay.RunWebSocketLegAsync(ws, ct);
            return Results.Empty;
        }).ExcludeFromDescription();
        return group;
    }
}