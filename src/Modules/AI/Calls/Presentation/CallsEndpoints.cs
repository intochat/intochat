using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

public sealed record JoinCallRequest(
    string RoomId,
    string ConversationId,
    string? DisplayName = null,
    bool? IncludeIno = null,
    string? HostBrain = null,
    string? ModelId = null,
    string? Voice = null);
public sealed record LeaveCallRequest(string RoomId, string? HostBrain = null);
public sealed record CreateInviteRequest(string ConversationId, int? TtlMinutes = null, string? HostBrain = null);
public sealed record JoinByInviteRequest(string InviteCode, string? DisplayName = null);
public sealed record RealtimeSessionRequest(string? Voice = null, string? Instructions = null);
public sealed record StartCallRequest(
    string ConversationId,
    string? Mode = null,
    bool IncludeIno = true,
    string? RoomId = null,
    bool VideoEnabled = false,
    string? HostBrain = null);

public sealed record WorkerTranscriptRequest(
    string RoomId,
    string BrainId,
    string ConversationId,
    string SpeakerName,
    string Transcript,
    int HumanCount = 1,
    bool PushToAsk = false,
    bool AlreadySpokenByRealtime = false,
    string? TurnId = null,
    string? ModelId = null);

public sealed record WorkerTranscriptResponse(
    bool ShouldRespond,
    string? ReplyText = null);

public sealed record WorkerBrainTurnRequest(
    string BrainId,
    string ConversationId,
    string RoomId,
    string Request,
    string? CallId = null,
    string? ModelId = null);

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

public sealed record WorkerToolCallRequest(
    string BrainId,
    string ToolName,
    JsonElement? Arguments = null,
    string? CallId = null,
    string? RoomId = null,
    string? ConversationId = null);

public sealed record WorkerToolCallResponse(
    bool Succeeded,
    string? Result = null,
    string? Error = null);

internal static class CallsEndpoints
{
    public static void MapCallsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/calls/join", async (HttpContext http, JoinCallHandler handler, INeuronProxies brains, CancellationToken ct) =>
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

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var hostBrain))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            var participant = new IntoChat.OS.Modules.AI.Calls.Domain.Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);

            var resolvedModel = req.ModelId;
            var resolvedVoice = req.Voice;
            if (hostBrain == caller.Brain && (string.IsNullOrWhiteSpace(resolvedModel) || string.IsNullOrWhiteSpace(resolvedVoice)))
            {
                var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(nameof(CallsEndpoints));
                var (userModel, userVoice) = await TryReadBrainVoicePreferencesAsync(brains, caller.Brain, logger, ct).ConfigureAwait(false);
                resolvedModel ??= userModel;
                resolvedVoice ??= userVoice;
            }

            try
            {
                var ticket = await handler.HandleAsync(
                    CallId.From(req.RoomId),
                    req.ConversationId.Trim(),
                    participant,
                    ct,
                    includeIno: req.IncludeIno,
                    brainId: caller.Brain.Value,
                    hostBrain: hostBrain,
                    modelId: resolvedModel,
                    voice: resolvedVoice).ConfigureAwait(false);

                return Results.Ok(ticket);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapPost("/ai/calls/leave", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<LeaveCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId))
            {
                return Results.BadRequest(new { error = "roomId is required." });
            }

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var hostBrain))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            try
            {
                await handler.LeaveAsync(CallId.From(req.RoomId), ParticipantId.From(caller.Brain.Value), ct, hostBrain: hostBrain).ConfigureAwait(false);
                return Results.NoContent();
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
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

            if (!string.IsNullOrWhiteSpace(req.HostBrain)
                && !string.Equals(req.HostBrain.Trim(), caller.Brain.Value, StringComparison.Ordinal))
            {
                return Results.Problem(
                    title: "Forbidden",
                    detail: "Only the room's host brain may start or configure a call room.",
                    statusCode: StatusCodes.Status403Forbidden);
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
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return Results.BadRequest(new { error = "roomId is required." }); }

            var queryHost = http.Request.Query["hostBrain"].FirstOrDefault();
            if (!TryResolveHostBrain(queryHost, caller.Brain, out var hostBrain))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            try
            {
                var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                return status is null ? Results.NotFound() : Results.Ok(status);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapPost("/ai/calls/{roomId}/invite", async (HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
            if (string.IsNullOrWhiteSpace(roomId)) { return Results.BadRequest(new { error = "roomId is required." }); }

            var req = await http.Request.ReadFromJsonAsync<CreateInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "conversationId is required." });
            }

            if (!string.IsNullOrWhiteSpace(req.HostBrain)
                && !string.Equals(req.HostBrain.Trim(), caller.Brain.Value, StringComparison.Ordinal))
            {
                return Results.Problem(
                    title: "Forbidden",
                    detail: "Only the room's host brain may create call invites.",
                    statusCode: StatusCodes.Status403Forbidden);
            }

            try
            {
                var ttl = TimeSpan.FromMinutes(req.TtlMinutes is > 0 and <= 1440 ? req.TtlMinutes.Value : 120);
                var invite = await handler.CreateInviteAsync(CallId.From(roomId), req.ConversationId.Trim(), ttl, ct, hostBrain: caller.Brain).ConfigureAwait(false);
                return Results.Ok(invite);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapPost("/ai/calls/join-by-invite", async (HttpContext http, JoinCallHandler handler, EdgeAuthority edge, CancellationToken ct) =>
        {
            var req = await http.Request.ReadFromJsonAsync<JoinByInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.InviteCode))
            {
                return Results.BadRequest(new { error = "inviteCode is required." });
            }

            var stamped = AIModule.StampedCaller(http);
            var targetHostBrain = CallInviteCode.TryParse(req.InviteCode, out var parsedHost, out _) && BrainId.IsValid(parsedHost)
                ? new BrainId(parsedHost)
                : new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

            using var callerScope = stamped is null
                ? edge.Enter(edge.Module(AIModule.ModuleName, targetHostBrain))
                : null;

            try
            {
                var participantId = stamped is null ? (ParticipantId?)null : ParticipantId.From(stamped.Brain.Value);
                var ticket = await handler.JoinByInviteAsync(
                    req.InviteCode.Trim(),
                    req.DisplayName ?? stamped?.Brain.Value ?? "Guest",
                    ct,
                    authenticatedParticipantId: participantId).ConfigureAwait(false);
                return ticket is null ? Results.NotFound(new { error = "Invite code is invalid or expired." }) : Results.Ok(ticket);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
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

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? IntoChatOSNames.DefaultOwnerBrainId : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId, brainId.Value);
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

            var callRoom = brains.Get<ICallRoom>(ICallRoom.IdOf(brainId, req.RoomId.Trim()));
            var shouldRespond = await callRoom.ShouldInoRespond(req.Transcript, req.PushToAsk, fallbackHumanCount: req.HumanCount, ct: ct).ConfigureAwait(false);
            if (!shouldRespond)
            {
                return Results.Ok(new WorkerTranscriptResponse(ShouldRespond: false));
            }

            var engine = brains.Get<IAgentTurnEngine>(new NeuronId(brainId, "ai.turn-engine", IAgentTurnEngine.DefaultKey));
            var defaultAgent = (http.RequestServices.GetService<IntoChat.OS.Host.Conversations.ConversationDefaults>()
                ?? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic).DefaultAgentId;
            var prompt = $"[Call {req.RoomId.Trim()} | {req.SpeakerName}]: {req.Transcript.Trim()}";
            var outcome = await engine.ExecuteTurnAsync(
                new AgentTurnRequest(defaultAgent, convKey, prompt, FormatCallMessageId(req.RoomId, turnId), ModelId: req.ModelId),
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

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? IntoChatOSNames.DefaultOwnerBrainId : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId, brainId.Value);
            var callId = string.IsNullOrWhiteSpace(req.CallId) ? Guid.NewGuid().ToString("N")[..12] : req.CallId.Trim();

            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            var engine = brains.Get<IAgentTurnEngine>(new NeuronId(brainId, "ai.turn-engine", IAgentTurnEngine.DefaultKey));
            var defaultAgent = (http.RequestServices.GetService<IntoChat.OS.Host.Conversations.ConversationDefaults>()
                ?? IntoChat.OS.Host.Conversations.ConversationDefaults.Generic).DefaultAgentId;
            var outcome = await engine.ExecuteTurnAsync(
                new AgentTurnRequest(defaultAgent, convKey, req.Request.Trim(), FormatCallMessageId(req.RoomId, callId), ModelId: req.ModelId),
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

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? IntoChatOSNames.DefaultOwnerBrainId : req.BrainId.Trim());
            var convKey = NormalizeConversationKey(req.ConversationId, brainId.Value);

            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            var conv = brains.Get<IConversation>(new NeuronId(brainId, IConversation.Type, convKey));
            var model = new ModelId(string.IsNullOrWhiteSpace(req.ModelId) ? "gpt-realtime" : req.ModelId.Trim());
            await conv.Voiced(req.Heard ?? string.Empty, req.Reply ?? string.Empty, model, req.TurnId.Trim()).ConfigureAwait(false);
            return Results.Ok(new { recorded = true });
        }).AllowAnonymous();

        endpoints.MapPost("/ai/calls/worker/tool", async (
            HttpContext http,
            IConfiguration configuration,
            INeuronProxies brains,
            EdgeAuthority edge,
            CancellationToken ct) =>
        {
            if (!IsValidWorkerKey(http, configuration)) { return Results.Unauthorized(); }

            WorkerToolCallRequest? req;
            try
            {
                req = await http.Request.ReadFromJsonAsync<WorkerToolCallRequest>(ct).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON body." });
            }

            if (req is null || string.IsNullOrWhiteSpace(req.ToolName))
            {
                return Results.BadRequest(new { error = "toolName is required." });
            }

            var brainId = new BrainId(string.IsNullOrWhiteSpace(req.BrainId) ? IntoChatOSNames.DefaultOwnerBrainId : req.BrainId.Trim());
            using var callerScope = edge.Enter(edge.Person(brainId.Value, brainId.Value, brainId));

            try
            {
                var (found, result) = await TalkToolDispatcher.TryExecuteCuratedToolAsync(
                    brains,
                    brainId,
                    req.ToolName,
                    req.Arguments,
                    ct).ConfigureAwait(false);
                if (!found)
                {
                    return Results.BadRequest(new { error = $"Unknown worker tool '{req.ToolName.Trim()}'." });
                }

                return Results.Ok(new WorkerToolCallResponse(Succeeded: true, Result: result));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Results.Ok(new WorkerToolCallResponse(Succeeded: false, Error: ex.Message));
            }
        }).AllowAnonymous();
    }

    internal static bool IsValidWorkerKey(HttpContext http, IConfiguration configuration)
    {
        var expected = configuration[$"{LiveKitOptions.SectionName}:WorkerKey"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            return false;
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

    private static bool TryResolveHostBrain(string? requestedHostBrain, BrainId callerBrain, out BrainId hostBrain)
    {
        if (string.IsNullOrWhiteSpace(requestedHostBrain))
        {
            hostBrain = callerBrain;
            return true;
        }

        var trimmed = requestedHostBrain.Trim();
        if (!BrainId.IsValid(trimmed))
        {
            hostBrain = default;
            return false;
        }

        hostBrain = new BrainId(trimmed);
        return true;
    }

    private static async Task<(string? ModelId, string? Voice)> TryReadBrainVoicePreferencesAsync(
        INeuronProxies brains,
        BrainId brainId,
        ILogger? logger,
        CancellationToken ct)
    {
        _ = ct;
        try
        {
            var settings = await brains.Get<IUserSettings>(new NeuronId(brainId, "os.settings", "settings")).Read().ConfigureAwait(false);
            var model = settings.RoleOf(ModelRole.Chat)?.Value;
            var rawVoice = settings.Variables?.FirstOrDefault(static v => string.Equals(v.Key, "ai.voice.persona", StringComparison.Ordinal))?.Value;
            var voice = VoiceSettings.NormalizeVoicePersona(rawVoice);
            return (string.IsNullOrWhiteSpace(model) ? null : model.Trim(), voice);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogDebug(ex, "Could not read voice preferences for brain {BrainId}.", brainId.Value);
            return (null, null);
        }
    }

    internal static string FormatCallMessageId(string? roomId, string turnOrCallId)
    {
        var safeRoom = SanitizeRunSegment(string.IsNullOrWhiteSpace(roomId) ? "room" : roomId);
        var safeTurn = SanitizeRunSegment(turnOrCallId);
        return $"call-{safeRoom}-{safeTurn}/user";
    }

    private static string SanitizeRunSegment(string value)
        => value.Trim().Replace('/', '-');

    internal static string NormalizeConversationKey(string conversationId, string brainId)
    {
        var clean = (conversationId ?? string.Empty).Trim().TrimStart('/');
        if (!string.IsNullOrWhiteSpace(brainId))
        {
            var brainPrefix = brainId.Trim() + "/";
            if (clean.StartsWith(brainPrefix, StringComparison.Ordinal))
            {
                clean = clean[brainPrefix.Length..].TrimStart('/');
            }
        }

        const string conversationsPrefix = "conversations/";
        while (clean.StartsWith(conversationsPrefix, StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[conversationsPrefix.Length..].TrimStart('/');
        }

        if (string.IsNullOrWhiteSpace(clean))
        {
            clean = "main";
        }

        return $"{conversationsPrefix}{clean}";
    }
}
