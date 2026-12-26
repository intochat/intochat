using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Media;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Software.Calls.Presentation;

internal static class CallsArchiveAndInviteEndpoints
{
    public static void MapCallsArchiveAndInviteEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/ai/calls/archive", HandleListArchiveAsync);
        endpoints.MapGet("/ai/calls/archive/{roomId}", HandleReadArchiveAsync);
        endpoints.MapPost("/ai/calls/sync", HandleSyncAsync);
        endpoints.MapGet("/ai/calls/{roomId}/transcript", HandleTranscriptAsync);
        endpoints.MapPost("/ai/calls/{roomId}/invite", HandleInviteAsync);
        endpoints.MapPost("/ai/calls/join-by-invite", HandleJoinByInviteAsync);
    }

    private static async Task<IResult> HandleListArchiveAsync(HttpContext http, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
        var items = await archive.ListLocalAsync(caller.Brain, 50, ct).ConfigureAwait(false);
        return Results.Json(items, PluginsMediaJsonContext.Default.CallArchiveItemArray);
    }

    private static async Task<IResult> HandleReadArchiveAsync(HttpContext http, string roomId, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
        var record = await archive.ReadLocalAsync(caller.Brain, roomId.Trim(), ct).ConfigureAwait(false);
        return record is null ? Results.NotFound() : Results.Json(record, PluginsMediaJsonContext.Default.CallRecordDto);
    }

    private static async Task<IResult> HandleSyncAsync(HttpContext http, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var sync = http.RequestServices.GetRequiredService<CallArchiveSync>();
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.SyncCallsRequest, ct).ConfigureAwait(false);
        var hosts = (req?.HostBrains ?? [])
            .Where(static id => !string.IsNullOrWhiteSpace(id) && BrainId.IsValid(id.Trim()))
            .Select(static id => new BrainId(id.Trim()))
            .ToArray();
        var result = await sync.SyncAsync(caller.Brain, caller.For?.Account ?? caller.Brain.Value, hosts, ct).ConfigureAwait(false);
        return Results.Json(result, PluginsMediaJsonContext.Default.CallArchiveSyncResult);
    }

    private static async Task<IResult> HandleTranscriptAsync(
        HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        if (string.IsNullOrWhiteSpace(roomId)) { return CallsEndpoints.BadError("roomId is required."); }
        if (!CallTargetResolver.TryResolveHostBrain(http.Request.Query["hostBrain"].FirstOrDefault(), caller.Brain, out var hostBrain))
        {
            return CallsEndpoints.BadError("Invalid hostBrain.");
        }

        try
        {
            var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
            if (status is null) { return Results.NotFound(); }
            var lines = await handler.ReadTranscriptAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
            return Results.Json(lines, PluginsMediaJsonContext.Default.CallTranscriptLineArray);
        }
        catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
    }

    private static async Task<IResult> HandleInviteAsync(
        HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        if (string.IsNullOrWhiteSpace(roomId)) { return CallsEndpoints.BadError("roomId is required."); }
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.CreateInviteRequest, ct).ConfigureAwait(false);
        if (req is null || string.IsNullOrWhiteSpace(req.ConversationId)) { return CallsEndpoints.BadError("conversationId is required."); }
        if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return CallsEndpoints.BadError("Invalid hostBrain."); }
        if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
        {
            return CallsEndpoints.BadError("Invalid conversationId.");
        }

        try
        {
            var canonicalRoomId = CallTargetResolver.NormalizeRoomId(roomId, canonicalConvId);
            var ttl = TimeSpan.FromMinutes(req.TtlMinutes is > 0 and <= 1440 ? req.TtlMinutes.Value : 120);
            var invite = await handler.CreateInviteAsync(CallId.From(canonicalRoomId), canonicalConvId, ttl, ct, hostBrain: callHost).ConfigureAwait(false);
            return Results.Json(invite, PluginsMediaJsonContext.Default.CallInviteTicket);
        }
        catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
    }

    private static async Task<IResult> HandleJoinByInviteAsync(HttpContext http, JoinCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller || GuestSurface.Is(caller)) { return Results.Unauthorized(); }
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.JoinByInviteRequest, ct).ConfigureAwait(false);
        if (req is null || string.IsNullOrWhiteSpace(req.InviteCode)) { return CallsEndpoints.BadError("inviteCode is required."); }

        try
        {
            var ticket = await handler.JoinByInviteAsync(
                req.InviteCode.Trim(), req.DisplayName ?? caller.Brain.Value, ct, ParticipantId.From(caller.Brain.Value)).ConfigureAwait(false);
            return ticket is null
                ? Results.Json(new CallErrorResponse("Invite code is invalid or expired."), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status404NotFound)
                : Results.Json(ticket, PluginsMediaJsonContext.Default.RoomJoinToken);
        }
        catch (UnauthorizedAccessException ex) { return CallsEndpoints.Forbidden(ex); }
    }
}
