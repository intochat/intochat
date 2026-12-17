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
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Presentation;

internal static class CallsEndpoints
{
    public static void MapCallsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/calls/join", async (HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct) =>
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

            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            var conversationHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolvedConversationHost)
                ? resolvedConversationHost
                : callHost;
            if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
            {
                return Results.BadRequest(new { error = "Invalid conversationId." });
            }

            var canonicalRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, canonicalConvId);
            var participant = new IntoChat.OS.Modules.AI.Calls.Domain.Participant(
                ParticipantId.From(caller.Brain.Value),
                string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
                ParticipantKind.Human);

            var resolvedModel = req.ModelId;
            var resolvedVoice = req.Voice;
            var logger = loggerFactory.CreateLogger(nameof(CallsEndpoints));
            if (string.IsNullOrWhiteSpace(resolvedModel) || string.IsNullOrWhiteSpace(resolvedVoice))
            {
                var (userModel, userVoice) = await CallActivityNotifier.TryReadBrainVoicePreferencesAsync(brains, caller.Brain, logger, ct).ConfigureAwait(false);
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
                await CallActivityNotifier.TryNotifyConversationCallActivityAsync(brains, conversationHost, canonicalConvId, canonicalRoomId, active: true, videoEnabled: isVideo, http.RequestServices, logger, callHost: callHost.Value).ConfigureAwait(false);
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

            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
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

        endpoints.MapPost("/ai/calls/leave", async (HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<LeaveCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.RoomId))
            {
                return Results.BadRequest(new { error = "roomId is required." });
            }

            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            var conversationHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolvedConversationHost)
                ? resolvedConversationHost
                : callHost;

            var cleanRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, "main");
            try
            {
                await handler.LeaveAsync(CallId.From(cleanRoomId), ParticipantId.From(caller.Brain.Value), ct, hostBrain: callHost).ConfigureAwait(false);
                var status = await handler.GetRoomStatusAsync(CallId.From(cleanRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
                var conversationId = !string.IsNullOrWhiteSpace(req.ConversationId) ? req.ConversationId.Trim() : status?.ConversationId;
                if (status is { HumanCount: 0 } && !string.IsNullOrWhiteSpace(conversationId))
                {
                    _ = CallActivityNotifier.TryNotifyConversationCallActivityAsync(brains, conversationHost, conversationId, cleanRoomId, active: false, videoEnabled: false, http.RequestServices, loggerFactory.CreateLogger(nameof(CallsEndpoints)), callHost: callHost.Value);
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

        endpoints.MapPost("/ai/calls/start", async (HttpContext http, StartCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }

            var req = await http.Request.ReadFromJsonAsync<StartCallRequest>(ct).ConfigureAwait(false);
            if (req is null || string.IsNullOrWhiteSpace(req.ConversationId))
            {
                return Results.BadRequest(new { error = "conversationId is required." });
            }

            if (!CallTargetResolver.TryResolveSharedCallTarget(req.HostBrain, req.ConversationId, caller.Brain, out var conversationHost, out var canonicalConvId))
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
                var canonicalRoomId = string.IsNullOrWhiteSpace(req.RoomId) ? null : CallTargetResolver.NormalizeRoomId(req.RoomId, canonicalConvId);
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
                    await CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                        brains,
                        conversationHost,
                        canonicalConvId,
                        startedRoomId,
                        active: true,
                        videoEnabled: req.VideoEnabled,
                        http.RequestServices,
                        loggerFactory.CreateLogger(nameof(CallsEndpoints)),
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
            if (!CallTargetResolver.TryResolveHostBrain(queryHost, caller.Brain, out var hostBrain))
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
            if (!CallTargetResolver.TryResolveHostBrain(queryHost, caller.Brain, out var hostBrain))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }

            try
            {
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

            if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost))
            {
                return Results.BadRequest(new { error = "Invalid hostBrain." });
            }
            if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId))
            {
                return Results.BadRequest(new { error = "Invalid conversationId." });
            }

            try
            {
                var canonicalRoomId = CallTargetResolver.NormalizeRoomId(roomId, canonicalConvId);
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
}
