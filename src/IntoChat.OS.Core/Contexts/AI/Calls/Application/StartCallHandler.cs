using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// Unified application service for starting any IntoChat voice or video call:
/// - When LiveKit is configured: ALL calls (1:1 audio, 1:1 video, peer, and group) use LiveKit PeerRoom
///   with the in-process pure-C# <see cref="IInoCallAgentHost"/>.
/// - Offline / standalone fallback (when LiveKit is not configured): 1:1 audio calls with the assistant fall back to
///   <c>/ai/talk</c> WebSocket voice mode.
/// </summary>
internal sealed partial class StartCallHandler(
    IVoiceClients voiceClients,
    TalkTicketStore tickets,
    IConfiguration configuration,
    ICallRoomRepository? rooms = null,
    IMediaRoomPort? mediaRoom = null,
    IAiCredentials? credentials = null,
    ILogger<StartCallHandler>? logger = null)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<StartCallHandler>.Instance;

    public async Task<VoiceReadiness> GetReadinessAsync(string brainId, CancellationToken ct)
    {
        var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
        var dictationReady = hear.Client is not null;
        var (dictationReachable, dictationError) = hear.Client is { } hearClient
            ? (voiceClients is VoiceClients
                ? (true, null)
                : await ProbeDictationAsync(brainId, hearClient, hear.Model, ct).ConfigureAwait(false))
            : (false, hear.Unavailable ?? "No speech-to-text model (Hear) is ready.");
        hear.Client?.Dispose();

        var speak = await voiceClients.Speak(brainId, ct).ConfigureAwait(false);
        // The local pipeline transcribes and synthesises, so it needs a dictation endpoint that
        // answers, not merely a resolved model.
        var localTalkReady = dictationReady && dictationReachable && speak.Client is not null;
        var localReason = !dictationReady
            ? (hear.Unavailable ?? "No speech-to-text model (Hear) is ready.")
            : !dictationReachable
                ? $"Speech-to-text did not answer: {dictationError}"
                : speak.Client is null
                    ? (speak.Unavailable ?? "No text-to-speech model (Speak) is ready.")
                    : null;
        speak.Client?.Dispose();

        var cloudReady = !string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"])
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"));
        if (!cloudReady)
        {
            var aiOptions = AIOptionsRuntime.Read(configuration);
            if (credentials is not null)
            {
                cloudReady = await ProviderFactoryRegistry.IsConfiguredAsync(AiProvider.AzureFoundry, aiOptions, credentials, ct).ConfigureAwait(false)
                    || await HasProviderKeyAsync(credentials, brainId, AiProvider.OpenAI, ct).ConfigureAwait(false)
                    || await HasProviderKeyAsync(credentials, brainId, AiProvider.Google, ct).ConfigureAwait(false);
            }
            else if (!string.IsNullOrWhiteSpace(aiOptions.AzureFoundry.Endpoint) && aiOptions.AzureFoundry.UseEntraId)
            {
                cloudReady = true;
            }
        }

        string? cloudReason = cloudReady ? null : "Azure AI Foundry, OpenAI, or Gemini Realtime voice is not configured.";
        if (cloudReady && !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]))
        {
            var lk = new LiveKitOptions();
            configuration.GetSection(LiveKitOptions.SectionName).Bind(lk);
            try
            {
                lk.EnsureSecureCredentials();
            }
            catch (InvalidOperationException ex)
            {
                cloudReady = false;
                cloudReason = ex.Message;
            }
        }

        return new VoiceReadiness(
            CloudWebRtcReady: cloudReady,
            LocalTalkReady: localTalkReady,
            DictationReady: dictationReady,
            CloudUnavailableReason: cloudReason,
            LocalUnavailableReason: localReason,
            DictationReachable: dictationReachable,
            DictationError: dictationError);
    }

    private async Task<(bool Reachable, string? Error)> ProbeDictationAsync(
        string brainId,
        ISpeechToTextClient client,
        ModelId? model,
        CancellationToken ct)
    {
        try
        {
            // A one-second silent WAV proves the credential, endpoint and deployment are reachable.
            // An empty transcript is a valid answer; a 401/404/timeout is not.
            using var wav = Pcm16Wav.SilentProbe(16_000);
            await client
                .GetTextAsync(wav, new SpeechToTextOptions { ModelId = model?.Value }, ct)
                .WaitAsync(ProbeTimeout, ct)
                .ConfigureAwait(false);
            return (true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Speech-to-text readiness probe failed for brain {BrainId}.", brainId);
            return (false, ex.Message);
        }
    }

    private async Task<bool> HasProviderKeyAsync(IAiCredentials creds, string brainId, AiProvider provider, CancellationToken ct)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(await creds.BrainKey(brainId, provider, ct).ConfigureAwait(false)))
            {
                return true;
            }

            var released = await creds.MaterializeAsync(AiIntegrations.IdOf(provider), ct).ConfigureAwait(false);
            return released.Values.Values.Any(static v => !string.IsNullOrWhiteSpace(v));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_checking_voice_provider_credential_r(_logger, ex);
            return false;
        }
    }

    public async Task<CallLaunchPlan> HandleAsync(
        Caller caller,
        string conversationId,
        VoiceModePreference preference,
        bool includeIno,
        string? roomId,
        CancellationToken ct,
        bool videoEnabled = false,
        BrainId? hostBrain = null)
    {
        var conversationBrain = hostBrain ?? caller.Brain;
        // A call is hosted by the caller's brain: that is the kernel whose agent can act as its
        // owner, and it is the brain that pays for the realtime model and STT. The conversation
        // may live in a friend's brain (a DM they created); it is a shared resource, not the
        // owner of the call.
        var callHost = caller.Brain;
        var isConversationHost = conversationBrain == caller.Brain;

        var isSovereign = IntoChat.OS.Host.Configuration.IntoChatOSNames.IsSovereignTopology(
            configuration[IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey]);
        var liveKitConfigured = mediaRoom?.IsConfigured
            ?? !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]);

        // On bare-metal Sovereign OS, 1:1 Owner <-> Ino audio calls prefer containerless direct UDS /ai/talk WebSocket
        // streaming (PipeWire -> Silero VAD -> SherpaOnnx/Whisper -> Ollama -> Kokoro 24kHz TTS) unless video, peer/group,
        // cross-brain, or explicit CloudWebRtc/PeerRoom mode is requested.
        var useDirectSovereignVoice = isSovereign
            && isConversationHost
            && includeIno
            && !videoEnabled
            && preference is VoiceModePreference.Auto or VoiceModePreference.LocalPipeline;

        // Unified LiveKit PeerRoom path for ALL calls (voice + video, 1:1 + group) when LiveKit is configured
        // (except containerless Sovereign 1:1 voice), or whenever multi-party / peer / video / cross-brain is requested.
        if (!useDirectSovereignVoice
            && (!isConversationHost
                || preference == VoiceModePreference.PeerRoom
                || !includeIno
                || videoEnabled
                || (preference != VoiceModePreference.LocalPipeline && liveKitConfigured)))
        {
            if (!liveKitConfigured)
            {
                return CallLaunchPlan.Unavailable("LiveKit media server is not configured for video or multi-participant calls.");
            }
            var resolvedRoom = string.IsNullOrWhiteSpace(roomId) ? CallId.Mint().Value : roomId.Trim();
            // The agent conversation must live in the call host's brain. When the thread belongs
            // to a friend, give the call its own local conversation instead of pointing the agent
            // at a neuron in the friend's brain.
            var agentConversationId = isConversationHost ? conversationId : resolvedRoom;
            if (rooms is not null)
            {
                var existing = await rooms.FindAsync(callHost, CallId.From(resolvedRoom), ct).ConfigureAwait(false);
                if (existing is null || existing.HumanCount == 0)
                {
                    await rooms.ConfigureAsync(
                        callHost,
                        CallId.From(resolvedRoom),
                        agentConversationId,
                        includeIno,
                        videoEnabled ? CallMedia.Video : CallMedia.Audio,
                        ct).ConfigureAwait(false);
                }
            }
            return CallLaunchPlan.ForPeerRoom(
                resolvedRoom,
                includeIno,
                videoEnabled,
                hostBrain: callHost.Value,
                conversationBrain: conversationBrain.Value);
        }

        // Offline / standalone fallback (LiveKit unconfigured or explicit LocalPipeline): 1:1 audio via /ai/talk WebSocket.
        var (localPlan, unavailableReason) = await TryStartLocalTalkAsync(caller, conversationId, ct).ConfigureAwait(false);
        return localPlan
            ?? CallLaunchPlan.Unavailable(
                !string.IsNullOrWhiteSpace(unavailableReason)
                    ? unavailableReason
                    : "No LiveKit media room or voice model is ready.");
    }

    private async Task<(CallLaunchPlan? Plan, string? UnavailableReason)> TryStartLocalTalkAsync(Caller caller, string conversationId, CancellationToken ct)
    {
        if (!ConversationId.TryParse(conversationId, out var parsedConv)) { return (null, null); }

        var talk = await voiceClients.Talk(caller.Brain.Value, parsedConv, ct).ConfigureAwait(false);
        if (talk.Client is null && talk.Cascaded is null)
        {
            return (null, talk.Unavailable);
        }

        talk.Client?.Dispose();
        talk.Cascaded?.Dispose();
        var (wsTicket, _) = tickets.Issue(caller, parsedConv);
        return (
            CallLaunchPlan.ForWebSocketTalk($"/ai/talk?conversation={Uri.EscapeDataString(conversationId)}&ticket={Uri.EscapeDataString(wsTicket)}"),
            null);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "checking voice provider credential readiness")]
    private static partial void Warn_checking_voice_provider_credential_r(ILogger logger, Exception exception);
}
