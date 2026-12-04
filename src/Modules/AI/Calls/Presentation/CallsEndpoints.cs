using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

public sealed record JoinCallRequest(string RoomId, string ConversationId, string? DisplayName = null, bool? IncludeIno = null);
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

public sealed record WorkerTranscriptRequest(
    string RoomId,
    string BrainId,
    string ConversationId,
    string SpeakerName,
    string Transcript,
    int HumanCount = 1,
    bool PushToAsk = false,
    bool AlreadySpokenByRealtime = false,
    string? TurnId = null);

public sealed record WorkerTranscriptResponse(
    bool ShouldRespond,
    string? ReplyText = null);

public sealed record WorkerBrainTurnRequest(
    string BrainId,
    string ConversationId,
    string RoomId,
    string Request,
    string? CallId = null);

public sealed record WorkerBrainTurnResponse(
    bool Succeeded,
    string? ReplyText = null,
    string? Error = null);

public sealed record WorkerExchangeRequest(
    string BrainId,
    string ConversationId,
    string Heard,
    string Reply,
    string ModelId,
    string TurnId);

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

            var participant = new IntoChat.OS.Modules.AI.Calls.Domain.Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);

            var ticket = await handler.HandleAsync(
                CallId.From(req.RoomId),
                req.ConversationId.Trim(),
                participant,
                ct,
                includeIno: req.IncludeIno,
                brainId: caller.Brain.Value).ConfigureAwait(false);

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

        endpoints.MapPost("/ai/calls/join-by-invite", async (HttpContext http, JoinCallHandler handler, EdgeAuthority edge, CancellationToken ct) =>
        {
            var req = await http.Request.ReadFromJsonAsync<JoinByInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.InviteCode))
            {
                return Results.BadRequest(new { error = "inviteCode is required." });
            }

            using var callerScope = AIModule.StampedCaller(http) is null
                ? edge.Enter(edge.Module(AIModule.ModuleName, ICallRoom.SystemBrain))
                : null;

            var ticket = await handler.JoinByInviteAsync(req.InviteCode.Trim(), req.DisplayName ?? "Guest", ct).ConfigureAwait(false);
            return ticket is null ? Results.NotFound(new { error = "Invite code is invalid or expired." }) : Results.Ok(ticket);
        }).AllowAnonymous().WithMetadata(IntoChat.OS.Host.Http.OptionalSessionMetadata.Instance);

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

        endpoints.MapPost("/ai/calls/worker/transcript", async (
            HttpContext http,
            IConfiguration configuration,
            INeuronProxies brains,
            EdgeAuthority edge,
            CancellationToken ct) =>
        {
            if (!IsValidWorkerKey(http, configuration)) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<WorkerTranscriptRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId) || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "roomId and conversationId are required." });
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? "default" : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId);
            var turnId = string.IsNullOrWhiteSpace(req.TurnId) ? Guid.NewGuid().ToString("N")[..12] : req.TurnId.Trim();

            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            if (!req.AlreadySpokenByRealtime && !string.IsNullOrWhiteSpace(req.Transcript))
            {
                var conv = brains.Get<IConversation>(new NeuronId(brainId, IConversation.Type, convKey));
                await conv.RecordCallUtterance(req.SpeakerName, req.Transcript.Trim(), turnId, ct).ConfigureAwait(false);
            }

            if (req.AlreadySpokenByRealtime)
            {
                return Results.Ok(new WorkerTranscriptResponse(ShouldRespond: false));
            }

            var callRoom = brains.Get<ICallRoom>(ICallRoom.IdOf(req.RoomId.Trim()));
            var shouldRespond = await callRoom.ShouldInoRespond(req.Transcript, req.PushToAsk, fallbackHumanCount: req.HumanCount, ct: ct).ConfigureAwait(false);
            if (!shouldRespond)
            {
                return Results.Ok(new WorkerTranscriptResponse(ShouldRespond: false));
            }

            var engine = brains.Get<IAgentTurnEngine>(new NeuronId(brainId, "ai.turn-engine", IAgentTurnEngine.Key(brainId.Value)));
            var prompt = $"[Call {req.RoomId.Trim()} | {req.SpeakerName}]: {req.Transcript.Trim()}";
            var outcome = await engine.ExecuteTurnAsync(
                new AgentTurnRequest("ino", convKey, prompt, $"call/{req.RoomId.Trim()}/{turnId}"),
                ct).ConfigureAwait(false);

            string? replyText = null;
            if (outcome.Succeeded)
            {
                var conv = brains.Get<IConversation>(new NeuronId(brainId, IConversation.Type, convKey));
                var view = await conv.Read().ConfigureAwait(false);
                replyText = view.Entries.OfType<Said>()
                    .LastOrDefault(static e => !e.Deleted && e.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Assistant)?.Text;
            }

            return Results.Ok(new WorkerTranscriptResponse(ShouldRespond: true, ReplyText: replyText));
        }).AllowAnonymous();

        endpoints.MapPost("/ai/calls/worker/brain-turn", async (
            HttpContext http,
            IConfiguration configuration,
            INeuronProxies brains,
            EdgeAuthority edge,
            CancellationToken ct) =>
        {
            if (!IsValidWorkerKey(http, configuration)) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<WorkerBrainTurnRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId) || string.IsNullOrWhiteSpace(req.Request))
            {
                return Results.BadRequest(new { error = "conversationId and request are required." });
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? "default" : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId);
            var callId = string.IsNullOrWhiteSpace(req.CallId) ? Guid.NewGuid().ToString("N")[..12] : req.CallId.Trim();

            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            var engine = brains.Get<IAgentTurnEngine>(new NeuronId(brainId, "ai.turn-engine", IAgentTurnEngine.Key(brainId.Value)));
            var outcome = await engine.ExecuteTurnAsync(
                new AgentTurnRequest("ino", convKey, req.Request.Trim(), $"call/{req.RoomId}/{callId}"),
                ct).ConfigureAwait(false);

            string? replyText = null;
            if (outcome.Succeeded)
            {
                var conv = brains.Get<IConversation>(new NeuronId(brainId, IConversation.Type, convKey));
                var view = await conv.Read().ConfigureAwait(false);
                replyText = view.Entries.OfType<Said>()
                    .LastOrDefault(static e => !e.Deleted && e.By is IntoChat.OS.Modules.Flutter.Conversations.Participant.Assistant)?.Text;
            }

            return Results.Ok(new WorkerBrainTurnResponse(outcome.Succeeded, replyText, outcome.Error));
        }).AllowAnonymous();

        endpoints.MapPost("/ai/calls/worker/exchange", async (
            HttpContext http,
            IConfiguration configuration,
            INeuronProxies brains,
            EdgeAuthority edge,
            CancellationToken ct) =>
        {
            if (!IsValidWorkerKey(http, configuration)) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<WorkerExchangeRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId) || string.IsNullOrWhiteSpace(req.TurnId))
            {
                return Results.BadRequest(new { error = "conversationId and turnId are required." });
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? "default" : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId);

            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            var conv = brains.Get<IConversation>(new NeuronId(brainId, IConversation.Type, convKey));
            var model = new ModelId(string.IsNullOrWhiteSpace(req.ModelId) ? "gpt-realtime" : req.ModelId.Trim());
            await conv.Voiced(req.Heard ?? string.Empty, req.Reply ?? string.Empty, model, req.TurnId.Trim()).ConfigureAwait(false);
            return Results.Ok(new { recorded = true });
        }).AllowAnonymous();
    }

    internal static bool IsValidWorkerKey(HttpContext http, IConfiguration configuration)
    {
        var expected = configuration[$"{LiveKitOptions.SectionName}:WorkerKey"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            expected = new LiveKitOptions().WorkerKey;
        }

        if (!http.Request.Headers.TryGetValue("X-Call-Worker-Key", out var headerValues))
        {
            return false;
        }

        var provided = headerValues.ToString();
        if (string.IsNullOrEmpty(provided))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return expectedBytes.Length == providedBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    private static string NormalizeConversationKey(string conversationId)
    {
        var trimmed = conversationId.Trim();
        return trimmed.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"conversations/{trimmed}";
    }
}
