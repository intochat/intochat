using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI.Media;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Presentation;

internal static class CallsEndpoints
{
    public static void MapCallsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/ai/calls/join", HandleJoinAsync);
        endpoints.MapPost("/ai/calls/assistant", HandleAssistantAsync);
        endpoints.MapPost("/ai/calls/leave", HandleLeaveAsync);
        endpoints.MapGet("/ai/calls/readiness", HandleReadinessAsync);
        endpoints.MapPost("/ai/calls/start", HandleStartAsync);
        endpoints.MapGet("/ai/calls/{roomId}", HandleGetRoomAsync);
        endpoints.MapCallsArchiveAndInviteEndpoints();
    }

    internal static IResult BadError(string message)
        => Results.Json(new CallErrorResponse(message), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status400BadRequest);

    internal static IResult Forbidden(UnauthorizedAccessException ex)
        => Results.Problem(title: "Forbidden", detail: ex.Message, statusCode: StatusCodes.Status403Forbidden);

    private static async Task<IResult> HandleJoinAsync(
        HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        JoinCallRequest? req;
        try { req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.JoinCallRequest, ct).ConfigureAwait(false); }
        catch (JsonException) { return BadError("Invalid JSON body."); }

        if (req is null || string.IsNullOrWhiteSpace(req.RoomId) || string.IsNullOrWhiteSpace(req.ConversationId))
        {
            return BadError("roomId and conversationId are required.");
        }
        if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }
        if (!CallTargetResolver.TryResolveSharedCallTarget(null, req.ConversationId, callHost, out _, out var canonicalConvId)) { return BadError("Invalid conversationId."); }

        var convHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolved) ? resolved : callHost;
        return await ExecuteJoinAsync(http, caller, req, callHost, convHost, canonicalConvId, handler, brains, loggerFactory, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> ExecuteJoinAsync(
        HttpContext http, Caller caller, JoinCallRequest req, BrainId callHost, BrainId convHost, string canonicalConvId,
        JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        var canonicalRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, canonicalConvId);
        var participant = new Participant(
            ParticipantId.From(caller.Brain.Value),
            string.IsNullOrWhiteSpace(req.DisplayName) ? caller.Brain.Value : req.DisplayName.Trim(),
            ParticipantKind.Human);
        var logger = loggerFactory.CreateLogger(nameof(CallsEndpoints));
        var (resolvedModel, resolvedVoice) = await ResolveVoicePrefsAsync(brains, caller.Brain, req.ModelId, req.Voice, logger, ct).ConfigureAwait(false);

        try
        {
            var ticket = await handler.HandleAsync(
                CallId.From(canonicalRoomId), canonicalConvId, participant, ct,
                req.IncludeIno, caller.Brain.Value, callHost, resolvedModel, resolvedVoice).ConfigureAwait(false);
            var roomStatus = await handler.GetRoomStatusAsync(CallId.From(canonicalRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
            await CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                brains, convHost, canonicalConvId, canonicalRoomId, true, roomStatus?.VideoEnabled ?? false, http.RequestServices, logger, callHost.Value).ConfigureAwait(false);
            return Results.Json(ticket, PluginsMediaJsonContext.Default.RoomJoinToken);
        }
        catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
    }

    private static async Task<(string? ModelId, string? Voice)> ResolveVoicePrefsAsync(
        INeuronProxies brains, BrainId brain, string? model, string? voice, ILogger logger, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(model) && !string.IsNullOrWhiteSpace(voice)) { return (model, voice); }
        var (userModel, userVoice) = await CallActivityNotifier.TryReadBrainVoicePreferencesAsync(brains, brain, logger, ct).ConfigureAwait(false);
        return (model ?? userModel, voice ?? userVoice);
    }

    private static async Task<IResult> HandleAssistantAsync(HttpContext http, JoinCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.SummonInoRequest, ct).ConfigureAwait(false);
        if (req is null || string.IsNullOrWhiteSpace(req.RoomId)) { return BadError("roomId is required."); }
        if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }

        try
        {
            var dispatch = await handler.SummonInoAsync(callHost, CallId.From(req.RoomId.Trim()), ct).ConfigureAwait(false);
            return dispatch.Dispatched
                ? Results.Json(dispatch, PluginsMediaJsonContext.Default.AgentDispatchResult)
                : Results.Problem(title: "The assistant could not join", detail: dispatch.Error, statusCode: StatusCodes.Status502BadGateway);
        }
        catch (InvalidOperationException ex) { return Results.Json(new CallErrorResponse(ex.Message), PluginsMediaJsonContext.Default.CallErrorResponse, statusCode: StatusCodes.Status404NotFound); }
        catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
    }

    private static async Task<IResult> HandleLeaveAsync(
        HttpContext http, JoinCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.LeaveCallRequest, ct).ConfigureAwait(false);
        if (req is null || string.IsNullOrWhiteSpace(req.RoomId)) { return BadError("roomId is required."); }
        if (!CallTargetResolver.TryResolveHostBrain(req.HostBrain, caller.Brain, out var callHost)) { return BadError("Invalid hostBrain."); }

        var convHost = CallTargetResolver.TryResolveHostBrain(req.ConversationHost, callHost, out var resolved) ? resolved : callHost;
        var cleanRoomId = CallTargetResolver.NormalizeRoomId(req.RoomId, "main");
        try
        {
            await handler.LeaveAsync(CallId.From(cleanRoomId), ParticipantId.From(caller.Brain.Value), ct, hostBrain: callHost).ConfigureAwait(false);
            var status = await handler.GetRoomStatusAsync(CallId.From(cleanRoomId), ct, hostBrain: callHost).ConfigureAwait(false);
            var convId = !string.IsNullOrWhiteSpace(req.ConversationId) ? req.ConversationId.Trim() : status?.ConversationId;
            if (status is { HumanCount: 0 } && !string.IsNullOrWhiteSpace(convId))
            {
                _ = CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                    brains, convHost, convId, cleanRoomId, false, false, http.RequestServices, loggerFactory.CreateLogger(nameof(CallsEndpoints)), callHost.Value);
            }
            return Results.NoContent();
        }
        catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
    }

    private static async Task<IResult> HandleReadinessAsync(HttpContext http, StartCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var readiness = await handler.GetReadinessAsync(caller.Brain.Value, ct).ConfigureAwait(false);
        return Results.Json(readiness, PluginsMediaJsonContext.Default.VoiceReadiness);
    }

    private static async Task<IResult> HandleStartAsync(
        HttpContext http, StartCallHandler handler, INeuronProxies brains, ILoggerFactory loggerFactory, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        var req = await http.Request.ReadFromJsonAsync(PluginsMediaJsonContext.Default.StartCallRequest, ct).ConfigureAwait(false);
        if (req is null || string.IsNullOrWhiteSpace(req.ConversationId)) { return BadError("conversationId is required."); }
        if (!CallTargetResolver.TryResolveSharedCallTarget(req.HostBrain, req.ConversationId, caller.Brain, out var convHost, out var canonicalConvId)) { return BadError("Invalid hostBrain."); }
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
            var plan = await handler.HandleAsync(caller, canonicalConvId, pref, req.IncludeIno, canonicalRoomId, ct, req.VideoEnabled, convHost).ConfigureAwait(false);
            if (plan.RoomId is { Length: > 0 } startedRoomId)
            {
                await CallActivityNotifier.TryNotifyConversationCallActivityAsync(
                    brains, convHost, canonicalConvId, startedRoomId, true, req.VideoEnabled, http.RequestServices, loggerFactory.CreateLogger(nameof(CallsEndpoints)), caller.Brain.Value).ConfigureAwait(false);
            }
            return Results.Json(plan, PluginsMediaJsonContext.Default.CallLaunchPlan);
        }
        catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
    }

    private static async Task<IResult> HandleGetRoomAsync(HttpContext http, string roomId, JoinCallHandler handler, CancellationToken ct)
    {
        if (http.GetStampedCaller() is not { } caller) { return Results.Unauthorized(); }
        if (string.IsNullOrWhiteSpace(roomId)) { return BadError("roomId is required."); }
        if (!CallTargetResolver.TryResolveHostBrain(http.Request.Query["hostBrain"].FirstOrDefault(), caller.Brain, out var hostBrain))
        {
            return BadError("Invalid hostBrain.");
        }

        try
        {
            var status = await handler.GetRoomStatusAsync(CallId.From(roomId), ct, hostBrain: hostBrain).ConfigureAwait(false);
            return status is null ? Results.NotFound() : Results.Json(status, PluginsMediaJsonContext.Default.CallRoomStatus);
        }
        catch (UnauthorizedAccessException ex) { return Forbidden(ex); }
    }
}
