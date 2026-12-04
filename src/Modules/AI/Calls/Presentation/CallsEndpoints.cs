using System.Text.Json;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

public sealed record JoinCallRequest(string RoomId, string ConversationId, string? DisplayName = null);
public sealed record LeaveCallRequest(string RoomId);
public sealed record CreateInviteRequest(string ConversationId, int? TtlMinutes = null);
public sealed record JoinByInviteRequest(string InviteCode, string? DisplayName = null);
public sealed record RealtimeSessionRequest(string? Voice = null, string? Instructions = null);
public sealed record StartCallRequest(
    string ConversationId,
    string? Mode = null,
    bool IncludeIno = true,
    string? RoomId = null,
    bool VideoEnabled = false);

internal static class CallsEndpoints
{
    public static void MapCallsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/calls/join", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            JoinCallRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<JoinCallRequest>(ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON body." });
            }

            if (req is null || string.IsNullOrWhiteSpace(req.RoomId) || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "roomId and conversationId are required." });
            }

            var participant = new Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);

            var ticket = await handler.HandleAsync(
                CallId.From(req.RoomId),
                req.ConversationId.Trim(),
                participant,
                ct).ConfigureAwait(false);

            return Results.Ok(ticket);
        });

        endpoints.MapPost("/ai/calls/leave", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<LeaveCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId))
            {
                return Results.BadRequest(new { error = "roomId is required." });
            }

            await handler.LeaveAsync(CallId.From(req.RoomId), ParticipantId.From(caller.Brain.Value), ct).ConfigureAwait(false);
            return Results.NoContent();
        });

        endpoints.MapGet("/ai/calls/readiness", async (HttpContext http, StartCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
            var readiness = await handler.GetReadinessAsync(caller.Brain.Value, ct).ConfigureAwait(false);
            return Results.Ok(readiness);
        });

        endpoints.MapPost("/ai/calls/start", async (HttpContext http, StartCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<StartCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "conversationId is required." });
            }

            var pref = req.Mode?.Trim().ToLowerInvariant() switch
            {
                "cloud" or "webrtc" => VoiceModePreference.CloudWebRtc,
                "local" => VoiceModePreference.LocalPipeline,
                "peer" or "group" => VoiceModePreference.PeerRoom,
                _ => VoiceModePreference.Auto,
            };

            var plan = await handler.HandleAsync(
                caller,
                req.ConversationId.Trim(),
                pref,
                req.IncludeIno,
                req.RoomId,
                ct,
                req.VideoEnabled).ConfigureAwait(false);
            return Results.Ok(plan);
        });

        endpoints.MapGet("/ai/calls/{roomId}", async (HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is null) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return Results.BadRequest(new { error = "roomId is required." }); }

            var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct).ConfigureAwait(false);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });

        endpoints.MapPost("/ai/calls/{roomId}/invite", async (HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is null) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return Results.BadRequest(new { error = "roomId is required." }); }

            var req = await http.Request.ReadFromJsonAsync<CreateInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "conversationId is required." });
            }

            var ttl = TimeSpan.FromMinutes(req.TtlMinutes is > 0 and <= 1440 ? req.TtlMinutes.Value : 120);
            var invite = await handler.CreateInviteAsync(CallId.From(roomId), req.ConversationId.Trim(), ttl, ct).ConfigureAwait(false);
            return Results.Ok(invite);
        });

        endpoints.MapPost("/ai/calls/join-by-invite", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            var req = await http.Request.ReadFromJsonAsync<JoinByInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.InviteCode))
            {
                return Results.BadRequest(new { error = "inviteCode is required." });
            }

            var ticket = await handler.JoinByInviteAsync(req.InviteCode.Trim(), req.DisplayName ?? "Guest", ct).ConfigureAwait(false);
            return ticket is null ? Results.NotFound(new { error = "Invite code is invalid or expired." }) : Results.Ok(ticket);
        });

        endpoints.MapPost("/ai/calls/realtime-session", async (HttpContext http, IRealtimeWebRtcTokenPort tokens, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            RealtimeSessionRequest? req = null;
            if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
            {
                req = await http.Request.ReadFromJsonAsync<RealtimeSessionRequest>(ct).ConfigureAwait(false);
            }

            try
            {
                var ticket = await tokens.MintSessionAsync(caller.Brain.Value, req?.Voice, req?.Instructions, ct).ConfigureAwait(false);
                return Results.Ok(ticket);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}
