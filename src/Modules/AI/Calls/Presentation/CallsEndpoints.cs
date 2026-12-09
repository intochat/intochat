using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

internal sealed record JoinCallRequest(
    string RoomId,
    string ConversationId,
    string? DisplayName = null,
    bool? IncludeIno = null,
    string? HostBrain = null,
    string? ConversationHost = null,
    string? ModelId = null,
    string? Voice = null);
internal sealed record LeaveCallRequest(string RoomId, string? HostBrain = null, string? ConversationHost = null, string? ConversationId = null);
internal sealed record SummonInoRequest(string RoomId, string? HostBrain = null);
internal sealed record SyncCallsRequest(string[] HostBrains);
internal sealed record CreateInviteRequest(string ConversationId, int? TtlMinutes = null, string? HostBrain = null, string? ConversationHost = null);
internal sealed record JoinByInviteRequest(string InviteCode, string? DisplayName = null);
internal sealed record StartCallRequest(
    string ConversationId,
    string? Mode = null,
    bool IncludeIno = true,
    string? RoomId = null,
    bool VideoEnabled = false,
    string? HostBrain = null);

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

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            var conversationHost = TryResolveHostBrain(req.ConversationHost, callHost, out var resolvedConversationHost)
                ? resolvedConversationHost
                : callHost;
            if (!TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
            {
                return Results.BadRequest(new { error = "Invalid conversationId." });
            }

            var canonicalRoomId = NormalizeRoomId(req.RoomId, canonicalConvId);
            var participant = new IntoChat.OS.Modules.AI.Calls.Domain.Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);

            var resolvedModel = req.ModelId;
            var resolvedVoice = req.Voice;
            if (string.IsNullOrWhiteSpace(resolvedModel) || string.IsNullOrWhiteSpace(resolvedVoice))
            {
                var logger = http.RequestServices.GetService<ILoggerFactory>()?.CreateLogger(nameof(CallsEndpoints));
                var (userModel, userVoice) = await TryReadBrainVoicePreferencesAsync(brains, caller.Brain, logger, ct).ConfigureAwait(false);
                resolvedModel ??= userModel;
                resolvedVoice ??= userVoice;
            }

            try
            {
                var ticket = await handler.HandleAsync(
                    CallId.From(canonicalRoomId),
                    canonicalConvId,
                    participant,
                    ct,
                    includeIno: req.IncludeIno,
                    brainId: caller.Brain.Value,
                    hostBrain: callHost,
                    modelId: resolvedModel,
                    voice: resolvedVoice).ConfigureAwait(false);

                var roomStatus = await handler.GetRoomStatusAsync(CallId.From(canonicalRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
                var isVideo = roomStatus?.VideoEnabled ?? false;
                await TryNotifyConversationCallActivityAsync(brains, conversationHost, canonicalConvId, canonicalRoomId, active: true, videoEnabled: isVideo, http.RequestServices, callHost: callHost.Value).ConfigureAwait(false);
                return Results.Ok(ticket);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapGet("/ai/calls/archive", async (HttpContext http, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
            var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
            var items = await archive.ListLocalAsync(caller.Brain, 50, ct).ConfigureAwait(false);
            return Results.Ok(items);
        });

        endpoints.MapGet("/ai/calls/archive/{roomId}", async (HttpContext http, string roomId, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
            var archive = http.RequestServices.GetRequiredService<CallArchiveGateway>();
            var record = await archive
                .ReadLocalAsync(caller.Brain, roomId.Trim(), ct)
                .ConfigureAwait(false);
            return record is null ? Results.NotFound() : Results.Ok(record);
        });

        endpoints.MapPost("/ai/calls/sync", async (HttpContext http, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var sync = http.RequestServices.GetRequiredService<CallArchiveSync>();
            var req = await http.Request.ReadFromJsonAsync<SyncCallsRequest>(ct).ConfigureAwait(false);
            var hosts = (req?.HostBrains ?? [])
                .Where(static id => !string.IsNullOrWhiteSpace(id) && BrainId.IsValid(id.Trim()))
                .Select(static id => new BrainId(id.Trim()))
                .ToArray();
            var result = await sync
                .SyncAsync(caller.Brain, caller.For?.Account ?? caller.Brain.Value, hosts, ct)
                .ConfigureAwait(false);
            return Results.Ok(result);
        });

        endpoints.MapPost("/ai/calls/assistant", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<SummonInoRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId))
            {
                return Results.BadRequest(new { error = "roomId is required." });
            }

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            try
            {
                var dispatch = await handler
                    .SummonInoAsync(callHost, CallId.From(req.RoomId.Trim()), ct)
                    .ConfigureAwait(false);
                return dispatch.Dispatched
                    ? Results.Ok(dispatch)
                    : Results.Problem(title: "The assistant could not join", detail: dispatch.Error, statusCode: StatusCodes.Status502BadGateway);
            }
            catch (InvalidOperationException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapPost("/ai/calls/leave", async (HttpContext http, JoinCallHandler handler, INeuronProxies brains, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<LeaveCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId))
            {
                return Results.BadRequest(new { error = "roomId is required." });
            }

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            var conversationHost = TryResolveHostBrain(req.ConversationHost, callHost, out var resolvedConversationHost)
                ? resolvedConversationHost
                : callHost;

            var cleanRoomId = NormalizeRoomId(req.RoomId, "main");
            try
            {
                await handler.LeaveAsync(CallId.From(cleanRoomId), ParticipantId.From(caller.Brain.Value), ct, hostBrain: callHost).ConfigureAwait(false);
                var status = await handler.GetRoomStatusAsync(CallId.From(cleanRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
                var conversationId = !string.IsNullOrWhiteSpace(req.ConversationId) ? req.ConversationId.Trim() : status?.ConversationId;
                if (status is { HumanCount: 0 } && !string.IsNullOrWhiteSpace(conversationId))
                {
                    _ = TryNotifyConversationCallActivityAsync(brains, conversationHost, conversationId, cleanRoomId, active: false, videoEnabled: false, http.RequestServices, callHost: callHost.Value);
                }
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

        endpoints.MapPost("/ai/calls/start", async (HttpContext http, StartCallHandler handler, INeuronProxies brains, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<StartCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "conversationId is required." });
            }

            if (!TryResolveSharedCallTarget(req.HostBrain, req.ConversationId, caller.Brain, out var conversationHost, out var canonicalConvId))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            var pref = req.Mode?.Trim().ToLowerInvariant() switch
            {
                "cloud" or "webrtc" => VoiceModePreference.CloudWebRtc,
                "local" => VoiceModePreference.LocalPipeline,
                "peer" or "group" => VoiceModePreference.PeerRoom,
                _ => VoiceModePreference.Auto,
            };

            try
            {
                var canonicalRoomId = string.IsNullOrWhiteSpace(req.RoomId) ? null : NormalizeRoomId(req.RoomId, canonicalConvId);
                var plan = await handler.HandleAsync(
                    caller,
                    canonicalConvId,
                    pref,
                    req.IncludeIno,
                    canonicalRoomId,
                    ct,
                    req.VideoEnabled,
                    hostBrain: conversationHost).ConfigureAwait(false);
                if (plan.RoomId is { Length: > 0 } startedRoomId)
                {
                    await TryNotifyConversationCallActivityAsync(
                        brains,
                        conversationHost,
                        canonicalConvId,
                        startedRoomId,
                        active: true,
                        videoEnabled: req.VideoEnabled,
                        http.RequestServices,
                        callHost: caller.Brain.Value).ConfigureAwait(false);
                }
                return Results.Ok(plan);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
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

        endpoints.MapGet("/ai/calls/{roomId}/transcript", async (
            HttpContext http,
            string roomId,
            JoinCallHandler handler,
            CancellationToken ct) =>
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
                // The room's own participant/friend check is the authorization for the transcript read.
                var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                if (status is null) { return Results.NotFound(); }

                var lines = await handler.ReadTranscriptAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
                return Results.Ok(lines);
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

            if (!TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            if (!TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
            {
                return Results.BadRequest(new { error = "Invalid conversationId." });
            }

            try
            {
                var canonicalRoomId = NormalizeRoomId(roomId, canonicalConvId);
                var ttl = TimeSpan.FromMinutes(req.TtlMinutes is > 0 and <= 1440 ? req.TtlMinutes.Value : 120);
                var invite = await handler.CreateInviteAsync(CallId.From(canonicalRoomId), canonicalConvId, ttl, ct, hostBrain: callHost).ConfigureAwait(false);
                return Results.Ok(invite);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });

        endpoints.MapPost("/ai/calls/join-by-invite", async (HttpContext http, JoinCallHandler handler, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller || GuestSurface.Is(caller))
            {
                return Results.Unauthorized();
            }

            var req = await http.Request.ReadFromJsonAsync<JoinByInviteRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.InviteCode))
            {
                return Results.BadRequest(new { error = "inviteCode is required." });
            }

            try
            {
                var participantId = ParticipantId.From(caller.Brain.Value);
                var ticket = await handler.JoinByInviteAsync(
                    req.InviteCode.Trim(),
                    req.DisplayName ?? caller.Brain.Value,
                    ct,
                    authenticatedParticipantId: participantId).ConfigureAwait(false);
                return ticket is null ? Results.NotFound(new { error = "Invite code is invalid or expired." }) : Results.Ok(ticket);
            }
            catch (UnauthorizedAccessException ex)
            {
                return Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);
            }
        });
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

    internal static bool TryResolveSharedCallTarget(
        string? requestedHostBrain,
        string rawConversationId,
        BrainId callerBrain,
        out BrainId hostBrain,
        out string canonicalConversationId)
    {
        var cleanConv = (rawConversationId ?? string.Empty).Trim();
        if (NeuronId.TryParse(cleanConv, out var parsedNeuron))
        {
            if (!string.IsNullOrWhiteSpace(requestedHostBrain)
                && !string.Equals(requestedHostBrain.Trim(), parsedNeuron.Brain.Value, StringComparison.Ordinal))
            {
                if (!TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
                {
                    canonicalConversationId = string.Empty;
                    return false;
                }
            }
            else
            {
                hostBrain = parsedNeuron.Brain;
            }

            var shortConv = NormalizeConversationKey(parsedNeuron.Key, hostBrain.Value);
            canonicalConversationId = shortConv.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
                ? shortConv["conversations/".Length..]
                : shortConv;
            return true;
        }

        if (!TryResolveHostBrain(requestedHostBrain, callerBrain, out hostBrain))
        {
            canonicalConversationId = string.Empty;
            return false;
        }

        var normalizedKey = NormalizeConversationKey(cleanConv, hostBrain.Value);
        canonicalConversationId = normalizedKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
            ? normalizedKey["conversations/".Length..]
            : normalizedKey;
        return true;
    }

    internal static string NormalizeRoomId(string rawRoomId, string canonicalConversationId)
    {
        var trimmed = (rawRoomId ?? string.Empty).Trim();
        if (trimmed.StartsWith("call-", StringComparison.OrdinalIgnoreCase))
        {
            var body = trimmed["call-".Length..];
            if (NeuronId.TryParse(body, out var parsed))
            {
                var shortKey = parsed.Key.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase)
                    ? parsed.Key["conversations/".Length..]
                    : parsed.Key;
                return $"call-{SanitizeRunSegment(shortKey)}";
            }
        }
        return trimmed.Contains('/', StringComparison.Ordinal)
            ? $"call-{SanitizeRunSegment(canonicalConversationId)}"
            : trimmed;
    }

    private static async Task TryNotifyConversationCallActivityAsync(
        INeuronProxies brains,
        BrainId hostBrain,
        string canonicalConversationId,
        string roomId,
        bool active,
        bool videoEnabled,
        IServiceProvider services,
        string? callHost = null)
    {
        try
        {
            var convKey = NormalizeConversationKey(canonicalConversationId, hostBrain.Value);
            var convNeuronId = new NeuronId(hostBrain, IntoChat.OS.Modules.Flutter.Conversations.IConversation.Type, convKey);
            IDisposable? hostScope = null;
            var callers = services.GetService<ICallerAmbient>();
            var edge = services.GetService<EdgeAuthority>();
            if (edge is not null)
            {
                if (callers?.Current is { } current && current.Brain != hostBrain)
                {
                    // The caller is in another brain (a friend-hosted thread): act as this
                    // module in the thread's brain instead of leaking the caller's scope.
                    hostScope = edge.Enter(edge.Module(AIModule.ModuleName, hostBrain));
                }
                else if (callers?.Current is null)
                {
                    var identity = services.GetService<IIdentityClient>();
                    var stamp = await BrainOwners.ResolveOwnerStampAsync(identity, hostBrain).ConfigureAwait(false);
                    hostScope = edge.Enter(stamp is not null ? stamp.ToPersonCaller(edge) : edge.Module(AIModule.ModuleName, hostBrain));
                }
            }
            using (hostScope)
            {
                await brains.Get<IntoChat.OS.Modules.Flutter.Conversations.IConversation>(convNeuronId)
                    .NotifyCallActivity(roomId, active, videoEnabled, hostBrain: callHost)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            services.GetService<ILoggerFactory>()
                ?.CreateLogger(nameof(CallsEndpoints))
                .LogDebug(ex, "Optional shared call activity fanout skipped for room '{RoomId}'.", roomId);
        }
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
