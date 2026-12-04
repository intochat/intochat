using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Calls.Application;

/// <summary>
/// Unified application service for starting any IntoChat voice call:
/// - 1:1 Me + Ino (Cloud Direct WebRTC or Local Whisper+Chat+Kokoro)
/// - 1:1 Me + Friend (Peer WebRTC room)
/// - Group Me + Friend + Ino (Peer WebRTC room with CallRoom wake-word/Push-to-Ask policy)
/// </summary>
internal sealed class StartCallHandler(
    IRealtimeWebRtcTokenPort webRtc,
    IVoiceClients voiceClients,
    TalkTicketStore tickets,
    IConfiguration configuration,
    ICallRoomRepository? rooms = null)
{
    public async Task<VoiceReadiness> GetReadinessAsync(string brainId, CancellationToken ct)
    {
        var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
        var dictationReady = hear.Client is not null;
        hear.Client?.Dispose();

        var speak = await voiceClients.Speak(brainId, ct).ConfigureAwait(false);
        var localTalkReady = dictationReady && speak.Client is not null;
        var localReason = !dictationReady
            ? (hear.Unavailable ?? "No speech-to-text model (Hear) is ready.")
            : speak.Client is null
                ? (speak.Unavailable ?? "No text-to-speech model (Speak) is ready.")
                : null;
        speak.Client?.Dispose();

        bool cloudReady;
        string? cloudReason = null;
        try
        {
            _ = await webRtc.MintSessionAsync(brainId, voice: null, instructions: null, ct).ConfigureAwait(false);
            cloudReady = true;
        }
        catch (InvalidOperationException ex)
        {
            cloudReady = false;
            cloudReason = ex.Message;
        }

        return new VoiceReadiness(
            CloudWebRtcReady: cloudReady,
            LocalTalkReady: localTalkReady,
            DictationReady: dictationReady,
            CloudUnavailableReason: cloudReason,
            LocalUnavailableReason: localReason);
    }

    public async Task<CallLaunchPlan> HandleAsync(
        Caller caller,
        string conversationId,
        VoiceModePreference preference,
        bool includeIno,
        string? roomId,
        CancellationToken ct,
        bool videoEnabled = false)
    {
        // Multi-party, Friend-to-Friend, or Video calls use a LiveKit PeerRoom
        if (preference == VoiceModePreference.PeerRoom || !includeIno || videoEnabled)
        {
            var resolvedRoom = string.IsNullOrWhiteSpace(roomId) ? $"call-{conversationId}" : roomId.Trim();
            if (rooms is not null)
            {
                var room = await rooms.GetOrCreateAsync(CallId.From(resolvedRoom), conversationId, ct).ConfigureAwait(false);
                room.SetIncludeIno(includeIno);
                if (videoEnabled) { room.EnableVideo(); }
                await rooms.SaveAsync(room, ct).ConfigureAwait(false);
            }
            return CallLaunchPlan.ForPeerRoom(resolvedRoom, includeIno, videoEnabled);
        }

        var topology = (configuration["IntoChatOS:Topology"] ?? configuration["IntoChatOS:Profile"] ?? string.Empty).Trim();
        var preferLocal = string.Equals(topology, "local", StringComparison.OrdinalIgnoreCase);

        // When running in Local profile with Auto preference, try Local Pipeline (/ai/talk) first.
        if (preference == VoiceModePreference.LocalPipeline || (preference == VoiceModePreference.Auto && preferLocal))
        {
            var localPlan = await TryStartLocalTalkAsync(caller, conversationId, ct).ConfigureAwait(false);
            if (localPlan is not null) { return localPlan; }
            if (preference == VoiceModePreference.LocalPipeline)
            {
                return CallLaunchPlan.Unavailable("No local voice model (Whisper + Chat + Kokoro) is ready.");
            }
        }

        // 1:1 Cloud Direct WebRTC (when Auto or CloudWebRtc)
        if (preference is VoiceModePreference.CloudWebRtc or VoiceModePreference.Auto)
        {
            try
            {
                var ticket = await webRtc.MintSessionAsync(caller.Brain.Value, voice: null, instructions: null, ct).ConfigureAwait(false);
                return CallLaunchPlan.ForDirectWebRtc(ticket);
            }
            catch (InvalidOperationException) when (preference == VoiceModePreference.Auto)
            {
                // Fall through to LocalTalk / WebSocket pipeline when Auto
            }
            catch (InvalidOperationException ex)
            {
                return CallLaunchPlan.Unavailable(ex.Message);
            }
        }

        // 1:1 Local Pipeline (Whisper + Chat + Kokoro) or Gemini Live over /ai/talk
        return await TryStartLocalTalkAsync(caller, conversationId, ct).ConfigureAwait(false)
            ?? CallLaunchPlan.Unavailable("No local or cloud voice model is ready.");
    }

    private async Task<CallLaunchPlan?> TryStartLocalTalkAsync(Caller caller, string conversationId, CancellationToken ct)
    {
        if (!ConversationId.TryParse(conversationId, out var parsedConv)) { return null; }

        var talk = await voiceClients.Talk(caller.Brain.Value, parsedConv, ct).ConfigureAwait(false);
        if (talk.Client is null) { return null; }

        talk.Client.Dispose();
        var (wsTicket, _) = tickets.Issue(caller, parsedConv);
        return CallLaunchPlan.ForWebSocketTalk($"/ai/talk?conversation={Uri.EscapeDataString(conversationId)}&ticket={Uri.EscapeDataString(wsTicket)}");
    }
}
