using System.Net.WebSockets;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Models.AzureFoundry;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal static partial class TalkEndpoint
{
    internal const int ClientInputRate = 16_000;
    internal const int ClientOutputRate = 24_000;
    internal const string BrainTurnToolName = TalkToolDispatcher.BrainTurnToolName;
    internal const int MaxBrainTurnCallsPerSession = TalkToolDispatcher.MaxBrainTurnCallsPerSession;
    private static readonly TimeSpan MaxSessionDuration = TimeSpan.FromMinutes(30);

    internal const string DefaultPersona =
        "You are Ino, a helpful voice assistant in IntoChat OS. "
        + "Use the 'run_brain_turn' tool when the user asks to check integrations, memory, files, web search, or apps. "
        + "Acknowledge briefly in 3 to 5 words while calling 'run_brain_turn', then speak a concise summary.";

    public static async Task<IResult> MintTicketAsync(HttpContext http, TalkTicketStore tickets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(tickets);
        http.Response.Headers.CacheControl = "no-store";
        if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        var (conversationId, error) = await ReadTicketConversationAsync(http, ct).ConfigureAwait(false);
        if (error is not null) { return error; }
        try
        {
            var (ticket, expiresInSeconds) = tickets.Issue(caller, conversationId);
            return Results.Json(new TalkTicketResponse(ticket, expiresInSeconds), PluginsMediaJsonContext.Default.TalkTicketResponse);
        }
        catch (InvalidOperationException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status429TooManyRequests); }
    }

    private static async Task<(ConversationId Id, IResult? Error)> ReadTicketConversationAsync(HttpContext http, CancellationToken ct)
    {
        string? raw = null;
        if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
        {
            try { raw = (await JsonSerializer.DeserializeAsync(http.Request.Body, PluginsMediaJsonContext.Default.TalkTicketRequest, ct).ConfigureAwait(false))?.Conversation; }
            catch (JsonException) { return (default, Results.Problem("Supply a JSON body with a 'conversation' id.", statusCode: StatusCodes.Status400BadRequest)); }
        }

        if (string.IsNullOrWhiteSpace(raw)) { raw = http.Request.Query["conversation"].ToString(); }
        if (string.IsNullOrWhiteSpace(raw) || !ConversationId.TryParse(raw, out var conversationId))
        {
            return (default, Results.Problem("A valid conversation id is required.", statusCode: StatusCodes.Status400BadRequest));
        }

        return (conversationId, null);
    }

    public static async Task Run(
        HttpContext http, INeuronProxies brain, IVoiceClients voice, IIntoChatOSBrains brains,
        CancellationToken ct, ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(brains);
        if (!TalkUpgradeValidator.TryValidateUpgradeRequest(http, out var conversationId, out var caller, out var ticketCallerScope)) { return; }

        using var _ = ticketCallerScope;
        var logger = loggerFactory?.CreateLogger("IntoChat.OS.Modules.AI.Voice.TalkEndpoint");
        var talk = await voice.Talk(caller!.Brain.Value, conversationId, ct).ConfigureAwait(false);
        if (!talk.IsReady && !TryResolveCloudTalkUri(http.RequestServices.GetService<IConfiguration>()))
        {
            await SendUnavailableAndCloseAsync(http, caller, talk.Unavailable, logger, ct).ConfigureAwait(false);
            return;
        }

        await RunActiveTalkSessionAsync(http, brain, brains, caller, conversationId, talk, loggerFactory, logger, ct).ConfigureAwait(false);
    }

    private static async Task SendUnavailableAndCloseAsync(
        HttpContext http, Caller caller, string? unavailable, ILogger? logger, CancellationToken ct)
    {
        var reason = unavailable ?? "Voice mode is unavailable.";
        if (http.RequestServices.GetService<LocalModelReadinessProbe>() is { } probe)
        {
            var readiness = await probe.ProbeAsync(caller.Brain, ct).ConfigureAwait(false);
            if (readiness.MissingOrUnhealthy.Length > 0) { reason = $"{reason} {LocalModelReadinessProbe.FormatUnavailableMessage(readiness)}"; }
        }

        using var errorTransport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), ct, logger);
        await SendErrorAndCloseAsync(errorTransport, reason, ct).ConfigureAwait(false);
    }

    private static async Task RunActiveTalkSessionAsync(
        HttpContext http, INeuronProxies brain, IIntoChatOSBrains brains, Caller caller,
        ConversationId conversationId, TalkVoice talk, ILoggerFactory? loggerFactory, ILogger? logger, CancellationToken ct)
    {
        var convKey = IConversation.KeyOf(conversationId);
        var conversation = brain.Get<IConversation>(new NeuronId(caller.Brain, IConversation.Type, convKey));
        var voicePersona = await VoiceSettings.ReadVoicePersonaAsync(brain, caller.Brain, ct, logger).ConfigureAwait(false);
        var locale = await VoiceLocalePolicy.ResolveForBrainAsync(brain, caller.Brain, logger, ct).ConfigureAwait(false);
        var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var recorder = http.RequestServices.GetService<CallRecordRecorder>();
        var preemption = http.RequestServices.GetService<IOwnerVoicePreemptionHook>();
        var leaseId = $"talk-{caller.Brain.Value}-{conversationId.Value}-{Guid.NewGuid():N}";
        using var lease = preemption?.BeginSession(leaseId);
        using var limitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limitCts.CancelAfter(MaxSessionDuration);
        using var timer = preemption is not null ? new PeriodicTimer(TimeSpan.FromSeconds(10), clock) : null;
        var heartbeat = timer is not null ? RunHeartbeatAsync(timer, preemption!, leaseId, limitCts.Token) : Task.CompletedTask;
        try
        {
            if (talk.Cascaded is { } cascaded) { await RunCascadedSessionAsync(http, cascaded, conversation, caller, conversationId, voicePersona, clock, logger, recorder, locale, limitCts.Token).ConfigureAwait(false); return; }
            if (!talk.IsReady && TryResolveCloudTalkUri(http.RequestServices.GetService<IConfiguration>(), out var cloudWsUri, out var entitlementToken))
            {
                await RunCloudOffloadSessionAsync(http, brain, brains, caller, conversationId, convKey, conversation, cloudWsUri, entitlementToken, locale, clock, recorder, loggerFactory, logger, limitCts.Token, ct).ConfigureAwait(false);
                return;
            }
            await RunRealtimeSessionAsync(http, brain, brains, caller, conversationId, convKey, conversation, talk, voicePersona, locale, clock, recorder, loggerFactory, logger, limitCts.Token, ct).ConfigureAwait(false);
        }
        finally { await limitCts.CancelAsync().ConfigureAwait(false); try { await heartbeat.ConfigureAwait(false); } catch (OperationCanceledException ex) { _ = ex; } }
    }

    private static async Task RunCascadedSessionAsync(
        HttpContext http, CascadedVoicePipeline cascaded, IConversation conversation, Caller caller, ConversationId conversationId,
        string? voicePersona, TimeProvider clock, ILogger? logger, CallRecordRecorder? recorder, VoiceLocalePolicy locale, CancellationToken limitCt)
    {
        using var _cascaded = cascaded;
        using var ws = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), limitCt, logger);
        await new CascadedTalkWebSocketBridge(
            ws, cascaded.Hear, cascaded.Speak, cascaded.Vad, cascaded.OpenChatAsync,
            conversation, caller.Brain, conversationId.Value, voicePersona, clock, logger!, recorder, locale)
            .RunAsync(limitCt).ConfigureAwait(false);
    }

    private static async Task RunRealtimeSessionAsync(
        HttpContext http, INeuronProxies brain, IIntoChatOSBrains brains, Caller caller, ConversationId conversationId,
        string convKey, IConversation conversation, TalkVoice talk, string? voicePersona, VoiceLocalePolicy locale,
        TimeProvider clock, CallRecordRecorder? recorder, ILoggerFactory? loggerFactory, ILogger? logger, CancellationToken limitCt, CancellationToken ct)
    {
        using var realtimeClient = talk.Client!;
        var surface = http.RequestServices.GetService<NeuronSurface>();
        var edge = http.RequestServices.GetService<EdgeAuthority>();
        var instructions = talk.RecordsItself ? null : await VoiceContextAssembler.BuildInstructionsAsync(brain, caller.Brain, conversation, "Assistant", true, logger!, ct, locale, edge).ConfigureAwait(false);
        var curatedTools = talk.RecordsItself ? null : await VoiceContextAssembler.BuildVoiceToolsAsync(brain, caller.Brain, convKey, surface, edge, logger, ct).ConfigureAwait(false);
        var options = BuildSessionOptions(talk, voicePersona, instructions, curatedTools, !talk.RecordsItself, locale.IsoCode);
        using var transport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), limitCt, logger);

        IRealtimeClientSession session;
        try { session = await realtimeClient.CreateSessionAsync(options, limitCt).ConfigureAwait(false); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is not null) { WarnOpeningRealtime(logger, error); }
            await SendErrorAndCloseAsync(transport, error.Message, ct).ConfigureAwait(false);
            return;
        }

        var capabilityPolicy = http.RequestServices.GetService<IBrainCapabilityPolicy>();
        await using (session.ConfigureAwait(false)) { await new TalkSessionBridge(transport, session, conversation, brains, caller.Brain.Value, talk, clock, logger!, curatedTools, loggerFactory, conversationId.Value, recorder, capabilityPolicy, caller).RunAsync(limitCt).ConfigureAwait(false); }
    }

    internal static bool TryResolveCloudTalkUri(IConfiguration? config)
        => TryResolveCloudTalkUri(config, out _, out _);

    internal static bool TryResolveCloudTalkUri(IConfiguration? config, out Uri wsUri, out string entitlementToken)
    {
        wsUri = null!;
        entitlementToken = config?["IntoChatOS:Cloud:ComputeEntitlementToken"]?.Trim() ?? string.Empty;
        var raw = config?["IntoChatOS:Cloud:TalkWebSocketUrl"] ?? config?["IntoChatOS:Cloud:BaseUrl"];
        if (string.IsNullOrWhiteSpace(raw) || string.IsNullOrWhiteSpace(entitlementToken) || !Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed)) { return false; }
        var scheme = parsed.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || parsed.Scheme.Equals("wss", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws";
        var path = parsed.AbsolutePath.Contains("/compute/v1/talk/ws", StringComparison.OrdinalIgnoreCase) ? parsed.AbsolutePath : "/compute/v1/talk/ws";
        wsUri = new UriBuilder(parsed) { Scheme = scheme, Path = path }.Uri;
        return true;
    }

    private static async Task RunCloudOffloadSessionAsync(
        HttpContext http, INeuronProxies brain, IIntoChatOSBrains brains, Caller caller, ConversationId conversationId,
        string convKey, IConversation conversation, Uri cloudWsUri, string entitlementToken, VoiceLocalePolicy locale,
        TimeProvider clock, CallRecordRecorder? recorder, ILoggerFactory? loggerFactory, ILogger? logger, CancellationToken limitCt, CancellationToken ct)
    {
        var surface = http.RequestServices.GetService<NeuronSurface>();
        var edge = http.RequestServices.GetService<EdgeAuthority>();
        var instructions = await VoiceContextAssembler.BuildInstructionsAsync(brain, caller.Brain, conversation, "Assistant", true, logger!, ct, locale, edge).ConfigureAwait(false);
        var curatedTools = await VoiceContextAssembler.BuildVoiceToolsAsync(brain, caller.Brain, convKey, surface, edge, logger, ct).ConfigureAwait(false);
        var setupJson = TalkSessionBridge.BuildCloudSetupFrameJson(instructions, curatedTools);
        using var transport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), limitCt, logger);
        await using var session = new TalkSessionBridge.CloudTalkWebSocketSession();
        await session.ConnectAndSetupAsync(cloudWsUri, entitlementToken, setupJson, limitCt).ConfigureAwait(false);
        var cloudTalk = new TalkVoice(null, null, false, ClientInputRate, null);
        var capabilityPolicy = http.RequestServices.GetService<IBrainCapabilityPolicy>();
        await new TalkSessionBridge(transport, session, conversation, brains, caller.Brain.Value, cloudTalk, clock, logger!, curatedTools, loggerFactory, conversationId.Value, recorder, capabilityPolicy, caller)
            .RunAsync(limitCt).ConfigureAwait(false);
    }

    private static async Task RunHeartbeatAsync(PeriodicTimer timer, IOwnerVoicePreemptionHook hook, string leaseId, CancellationToken ct)
    {
        try { while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false)) { hook.RenewSession(leaseId); } }
        catch (OperationCanceledException ex) { _ = ex; }
    }

    internal static RealtimeSessionOptions BuildSessionOptions(
        TalkVoice talk, string? voicePersona, string? instructions, IReadOnlyList<AITool>? curatedTools,
        bool enableInputTranscription = false, string? speechLanguage = null) => new()
        {
            Model = talk.Model is { Value.Length: > 0 } m ? AzureFoundryProviderFactory.DeploymentNameOf(m.Value) : null,
            Voice = voicePersona,
            InputAudioFormat = new RealtimeAudioFormat("audio/pcm", talk.InputRate),
            OutputAudioFormat = new RealtimeAudioFormat("audio/pcm", ClientOutputRate),
            VoiceActivityDetection = new VoiceActivityDetectionOptions { Enabled = true, AllowInterruption = true },
            TranscriptionOptions = enableInputTranscription ? new TranscriptionOptions { ModelId = "gpt-4o-mini-transcribe", SpeechLanguage = string.IsNullOrWhiteSpace(speechLanguage) ? VoiceLocalePolicy.DefaultEnglish.IsoCode : speechLanguage } : null,
            Instructions = instructions,
            Tools = curatedTools is null ? null : [.. curatedTools],
            ToolMode = talk.RecordsItself ? null : ChatToolMode.Auto,
        };

    internal static AITool CreateBrainTurnTool() => TalkToolDispatcher.CreateBrainTurnTool();
    internal static bool HasForbiddenQueryAuthToken(IQueryCollection query) => TalkUpgradeValidator.HasForbiddenQueryAuthToken(query);
    internal static bool IsOriginAllowed(HttpRequest request, KernelCorsOptions? cors) => TalkUpgradeValidator.IsOriginAllowed(request, cors);

    private static async Task SendErrorAndCloseAsync(TalkWebSocketTransport transport, string reason, CancellationToken ct)
    {
        await transport.SendEventAsync(new TalkError(reason), ct).ConfigureAwait(false);
        await transport.CloseSafelyAsync(WebSocketCloseStatus.InternalServerError, reason).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "opening realtime voice session")]
    private static partial void WarnOpeningRealtime(ILogger logger, Exception exception);
}
