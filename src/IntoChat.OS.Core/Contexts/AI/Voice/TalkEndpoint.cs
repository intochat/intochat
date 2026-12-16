using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using DigitalBrain.Brains;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.AI.Voice;

// Full-duplex WebSocket endpoint for voice mode (GET /ai/talk?conversation={id}).
// Wire: client -> Kernel PCM16 LE mono 16 kHz; Kernel -> client PCM16 LE mono 24 kHz; text frames are TalkJson TalkEvent.
internal static partial class TalkEndpoint
{
    internal const int ClientInputRate = 16_000;
    internal const int ClientOutputRate = 24_000;
    internal const string BrainTurnToolName = TalkToolDispatcher.BrainTurnToolName;
    internal const int MaxBrainTurnCallsPerSession = TalkToolDispatcher.MaxBrainTurnCallsPerSession;

    private static readonly TimeSpan MaxSessionDuration = TimeSpan.FromMinutes(30);
    private static readonly string[] ForbiddenQueryAuthParameters = ["access_token", "token", "authorization", "bearer"];

    internal const string DefaultPersona =
        "You are a helpful voice assistant. Keep spoken answers clear, natural, and concise. "
        + "You have full access to the user's connected integrations, plugins, MCP tools, and CRM (such as Muncly CRM) via the 'run_brain_turn' tool. "
        + "When the user asks you to check or update CRM data, use connected plugins/integrations, run OS tools, inspect memory, search the web, check files, or open/build apps, "
        + "never claim you lack access—briefly acknowledge in 3 to 5 natural words (for example, \"On it, checking now...\") while calling the 'run_brain_turn' tool "
        + "with their request, and then speak a concise summary of the result.";

    public static async Task<IResult> MintTicketAsync(HttpContext http, TalkTicketStore tickets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(tickets);

        http.Response.Headers.CacheControl = "no-store";
        if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value)) { return Results.StatusCode(StatusCodes.Status403Forbidden); }

        string? rawConversation = null;
        if (http.Request.ContentLength is > 0 || http.Request.HasJsonContentType())
        {
            try
            {
                var body = await JsonSerializer.DeserializeAsync(http.Request.Body, TalkJson.Default.TalkTicketRequest, ct).ConfigureAwait(false);
                rawConversation = body?.Conversation;
            }
            catch (JsonException)
            {
                return Results.Problem("Supply a JSON body with a 'conversation' id.", statusCode: StatusCodes.Status400BadRequest);
            }
        }

        if (string.IsNullOrWhiteSpace(rawConversation)) { rawConversation = http.Request.Query["conversation"].ToString(); }
        if (string.IsNullOrWhiteSpace(rawConversation) || !ConversationId.TryParse(rawConversation, out var conversationId))
        {
            return Results.Problem("A valid conversation id is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            var (ticket, expiresInSeconds) = tickets.Issue(caller, conversationId);
            return Results.Json(new TalkTicketResponse(ticket, expiresInSeconds), TalkJson.Default.TalkTicketResponse);
        }
        catch (InvalidOperationException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status429TooManyRequests);
        }
    }

    public static async Task Run(
        HttpContext http,
        INeuronProxies brain,
        IVoiceClients voice,
        IIntoChatOSBrains brains,
        CancellationToken ct,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(brain);
        ArgumentNullException.ThrowIfNull(voice);
        ArgumentNullException.ThrowIfNull(brains);

        if (!TryValidateUpgradeRequest(http, out var conversationId, out var caller, out var ticketCallerScope))
        {
            return;
        }

        using var _ = ticketCallerScope;
        var resolvedFactory = loggerFactory ?? NullLoggerFactory.Instance;
        var logger = resolvedFactory.CreateLogger("IntoChat.OS.Modules.AI.Voice.TalkEndpoint");

        var talk = await voice.Talk(caller!.Brain.Value, conversationId, ct).ConfigureAwait(false);
        if (!talk.IsReady)
        {
            var reason = talk.Unavailable ?? "Voice mode is unavailable.";
            if (http.RequestServices.GetService<LocalModelReadinessProbe>() is { } readinessProbe)
            {
                var readiness = await readinessProbe.ProbeAsync(caller.Brain, ct).ConfigureAwait(false);
                if (readiness.MissingOrUnhealthy.Length > 0)
                {
                    reason = $"{reason} {LocalModelReadinessProbe.FormatUnavailableMessage(readiness)}";
                }
            }

            using var errorTransport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), ct, logger);
            await SendErrorAndCloseAsync(errorTransport, reason, ct).ConfigureAwait(false);
            return;
        }

        var convKey = IConversation.KeyOf(conversationId);
        var conversation = brain.Get<IConversation>(new NeuronId(caller.Brain, IConversation.Type, convKey));
        var voicePersona = await VoiceSettings.ReadVoicePersonaAsync(brain, caller.Brain, ct, logger).ConfigureAwait(false);
        var locale = await Calls.Domain.VoiceLocalePolicy.ResolveForBrainAsync(brain, caller.Brain, logger, ct).ConfigureAwait(false);
        var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var recorder = http.RequestServices.GetService<Calls.Application.CallRecordRecorder>();
        var voicePreemption = http.RequestServices.GetService<IOwnerVoicePreemptionHook>();
        var voiceLeaseSessionId = $"talk-{caller.Brain.Value}-{conversationId.Value}-{Guid.NewGuid():N}";
        using var voicePreemptionLease = voicePreemption?.BeginSession(voiceLeaseSessionId);

        using var sessionLimitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        sessionLimitCts.CancelAfter(MaxSessionDuration);
        using var heartbeatTimer = voicePreemption is not null
            ? new PeriodicTimer(TimeSpan.FromSeconds(10), clock)
            : null;
        var heartbeatTask = heartbeatTimer is not null
            ? Task.Run(async () =>
            {
                try
                {
                    while (await heartbeatTimer.WaitForNextTickAsync(sessionLimitCts.Token).ConfigureAwait(false))
                    {
                        voicePreemption!.RenewSession(voiceLeaseSessionId);
                    }
                }
                catch (OperationCanceledException)
                {
                }
            }, sessionLimitCts.Token)
            : Task.CompletedTask;

        try
        {
            if (talk.Cascaded is { } cascaded)
            {
                using var _cascaded = cascaded;
                using var cascadedTransport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), sessionLimitCts.Token, logger);
                var cascadedBridge = new CascadedTalkWebSocketBridge(
                    cascadedTransport,
                    cascaded.Hear,
                    cascaded.Speak,
                    cascaded.Vad,
                    cascaded.OpenChatAsync,
                    conversation,
                    caller.Brain,
                    conversationId.Value,
                    voicePersona,
                    clock,
                    logger,
                    recorder,
                    locale);
                await cascadedBridge.RunAsync(sessionLimitCts.Token).ConfigureAwait(false);
                return;
            }

            using var realtimeClient = talk.Client!;
            var surface = http.RequestServices.GetService<DigitalBrain.Runtime.Http.Surface.NeuronSurface>();
            var edge = http.RequestServices.GetService<EdgeAuthority>();
            var instructions = talk.RecordsItself
                ? null
                : await VoiceContextAssembler.BuildInstructionsAsync(brain, caller.Brain, conversation, "Assistant", isSoloOwnerCall: true, logger, ct, locale, edge).ConfigureAwait(false);
            var curatedTools = talk.RecordsItself
                ? null
                : await VoiceContextAssembler.BuildVoiceToolsAsync(brain, caller.Brain, convKey, surface, edge, logger, ct).ConfigureAwait(false);

            var sessionOptions = BuildSessionOptions(
                talk,
                voicePersona,
                instructions,
                curatedTools,
                enableInputTranscription: !talk.RecordsItself,
                speechLanguage: locale.IsoCode);
            using var transport = new TalkWebSocketTransport(await http.WebSockets.AcceptWebSocketAsync().ConfigureAwait(false), sessionLimitCts.Token, logger);

            IRealtimeClientSession session;
            try
            {
                session = await realtimeClient.CreateSessionAsync(sessionOptions, sessionLimitCts.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Warn_opening_realtime_voice_session(logger, error);
                await SendErrorAndCloseAsync(transport, error.Message, ct).ConfigureAwait(false);
                return;
            }

            await using (session.ConfigureAwait(false))
            {
                var bridge = new TalkSessionBridge(transport, session, conversation, brains, caller.Brain.Value, talk, clock, logger, curatedTools, resolvedFactory, conversationId.Value, recorder);
                await bridge.RunAsync(sessionLimitCts.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            await sessionLimitCts.CancelAsync().ConfigureAwait(false);
            try { await heartbeatTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }
    }

    internal static RealtimeSessionOptions BuildSessionOptions(
        TalkVoice talk,
        string? voicePersona,
        string? instructions,
        IReadOnlyList<AITool>? curatedTools,
        bool enableInputTranscription = false,
        string? speechLanguage = null)
        => new()
        {
            Model = talk.Model is { Value.Length: > 0 } m
                ? IntoChat.OS.Modules.AI.Models.AzureFoundry.AzureFoundryProviderFactory.DeploymentNameOf(m.Value)
                : null,
            Voice = voicePersona,
            InputAudioFormat = new RealtimeAudioFormat("audio/pcm", talk.InputRate),
            OutputAudioFormat = new RealtimeAudioFormat("audio/pcm", ClientOutputRate),
            VoiceActivityDetection = new VoiceActivityDetectionOptions { Enabled = true, AllowInterruption = true },
            // LiveKit transcribes every track via ParticipantSpeechTranscriber (enableInputTranscription: false).
            // Standalone /ai/talk WebSocket has no separate Hear STT loop in native S2S mode, so enable input transcription
            // with explicit SpeechLanguage ("en" default) so Whisper never drifts into Spanish or Finnish on noise bursts.
            TranscriptionOptions = enableInputTranscription
                ? new TranscriptionOptions
                {
                    ModelId = "gpt-4o-mini-transcribe",
                    SpeechLanguage = string.IsNullOrWhiteSpace(speechLanguage)
                        ? Calls.Domain.VoiceLocalePolicy.DefaultEnglish.IsoCode
                        : speechLanguage,
                }
                : null,
            Instructions = instructions,
            Tools = curatedTools is null ? null : [.. curatedTools],
            ToolMode = talk.RecordsItself ? null : ChatToolMode.Auto,
        };

    internal static AITool CreateBrainTurnTool() => TalkToolDispatcher.CreateBrainTurnTool();

    internal static bool HasForbiddenQueryAuthToken(IQueryCollection query)
        => ForbiddenQueryAuthParameters.Any(query.ContainsKey);

    internal static bool IsOriginAllowed(HttpRequest request, KernelCorsOptions? cors)
    {
        var origins = request.Headers.Origin;
        if (origins.Count == 0) { return true; }
        if (origins.Count > 1) { return false; }

        var rawOrigin = origins[0];
        if (string.IsNullOrWhiteSpace(rawOrigin)) { return true; }

        var normalized = NormalizeOrigin(rawOrigin);
        if (normalized is null) { return false; }

        if (request.HttpContext?.Features.Get<IUnixPeerIdentityFeature>() is { IsUnixDomainSocket: true }
            && string.Equals(normalized, "http://localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var ownOrigin = request.Host.HasValue ? NormalizeOrigin($"{request.Scheme}://{request.Host.Value}") : null;
        if (ownOrigin is not null && string.Equals(normalized, ownOrigin, StringComparison.OrdinalIgnoreCase)) { return true; }

        var configuredOrigin = !string.IsNullOrWhiteSpace(cors?.AllowedOrigin) ? NormalizeOrigin(cors.AllowedOrigin) : null;
        return configuredOrigin is not null && string.Equals(normalized, configuredOrigin, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryValidateUpgradeRequest(
        HttpContext http,
        out ConversationId conversationId,
        out Caller? caller,
        out IDisposable? ticketCallerScope)
    {
        conversationId = default;
        caller = null;
        ticketCallerScope = null;

        if (!http.WebSockets.IsWebSocketRequest) { http.Response.StatusCode = StatusCodes.Status400BadRequest; return false; }
        if (HasForbiddenQueryAuthToken(http.Request.Query)) { http.Response.StatusCode = StatusCodes.Status401Unauthorized; return false; }

        var cors = http.RequestServices.GetService<IOptions<KernelCorsOptions>>()?.Value;
        if (!IsOriginAllowed(http.Request, cors)) { http.Response.StatusCode = StatusCodes.Status403Forbidden; return false; }

        var rawConversation = http.Request.Query["conversation"].ToString();
        if (string.IsNullOrWhiteSpace(rawConversation) || !ConversationId.TryParse(rawConversation, out conversationId))
        {
            http.Response.StatusCode = StatusCodes.Status400BadRequest;
            return false;
        }

        var stampedCaller = AIModule.StampedCaller(http);
        var rawTicket = http.Request.Query["ticket"].ToString();
        if (!string.IsNullOrWhiteSpace(rawTicket))
        {
            var ticketStore = http.RequestServices.GetService<TalkTicketStore>();
            if (ticketStore is null || !ticketStore.TryRedeem(rawTicket, conversationId, out var redeemedCaller))
            {
                http.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return false;
            }

            if (stampedCaller is not null && !SamePrincipal(stampedCaller, redeemedCaller))
            {
                http.Response.StatusCode = StatusCodes.Status403Forbidden;
                return false;
            }

            caller = redeemedCaller;
            if (stampedCaller is null)
            {
                ticketCallerScope = http.RequestServices.GetRequiredService<EdgeAuthority>().Enter(caller);
            }
        }
        else if (stampedCaller is not null)
        {
            caller = stampedCaller;
        }
        else
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return false;
        }

        if (caller is null || !caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            ticketCallerScope?.Dispose();
            ticketCallerScope = null;
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return false;
        }

        return true;
    }

    private static async Task SendErrorAndCloseAsync(TalkWebSocketTransport transport, string reason, CancellationToken ct)
    {
        await transport.SendEventAsync(new TalkError(reason), ct).ConfigureAwait(false);
        await transport.CloseSafelyAsync(WebSocketCloseStatus.InternalServerError, reason).ConfigureAwait(false);
    }

    private static bool SamePrincipal(Caller left, Caller right)
        => left.Brain == right.Brain
            && string.Equals(left.For?.Principal, right.For?.Principal, StringComparison.Ordinal)
            && string.Equals(left.For?.Account, right.For?.Account, StringComparison.Ordinal);

    private static string? NormalizeOrigin(string raw)
    {
        if (!Uri.TryCreate(raw.Trim().TrimEnd('/'), UriKind.Absolute, out var uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.AbsolutePath.Length > 1)
        {
            return null;
        }

        var host = uri.IdnHost.ToLowerInvariant();
        return uri.IsDefaultPort ? $"{uri.Scheme.ToLowerInvariant()}://{host}" : $"{uri.Scheme.ToLowerInvariant()}://{host}:{uri.Port}";
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "opening realtime voice session")]
    private static partial void Warn_opening_realtime_voice_session(ILogger logger, Exception exception);
}
