using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Domain;
using IntoChat.Software.Calls.Infrastructure;
using IntoChat.Software.Calls.Infrastructure.Media;
using IntoChat.Software.Calls.Infrastructure.Wire;
using IntoChat.Software.Calls.Presentation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Application;

internal sealed partial class StartCallHandler(
    IVoiceClients voiceClients,
    TalkTicketStore tickets,
    IConfiguration configuration,
    INeuronProxies? brains = null,
    IMediaRoomPort? mediaRoom = null,
    ICredentialResolver? credentials = null,
    ILogger<StartCallHandler>? logger = null,
    ICallTransportResolver? transportResolver = null)
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);

    public async Task<VoiceReadiness> GetReadinessAsync(string brainId, CancellationToken ct)
    {
        var hear = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
        var dictationReady = hear.Client is not null;
        var (dictationReachable, dictationError) = await CheckDictationAsync(brainId, hear, ct).ConfigureAwait(false);
        hear.Client?.Dispose();

        var speak = await voiceClients.Speak(brainId, ct).ConfigureAwait(false);
        var localTalkReady = dictationReady && dictationReachable && speak.Client is not null;
        var localReason = ResolveLocalUnavailableReason(hear, dictationReady, dictationReachable, dictationError, speak);
        speak.Client?.Dispose();

        var (cloudReady, cloudReason) = await CheckCloudReadinessAsync(brainId, ct).ConfigureAwait(false);
        return new VoiceReadiness(
            cloudReady, localTalkReady, dictationReady, cloudReason, localReason, dictationReachable, dictationError);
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
        var isConversationHost = conversationBrain == caller.Brain;
        var peerTransportReady = (transportResolver?.IsConfigured ?? false)
            || (mediaRoom?.IsConfigured ?? !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]));

        if (ShouldUsePeerRoom(isConversationHost, preference, includeIno, videoEnabled, peerTransportReady))
        {
            return await StartPeerRoomAsync(
                caller.Brain, conversationBrain, isConversationHost, conversationId, includeIno, roomId, videoEnabled, peerTransportReady, ct).ConfigureAwait(false);
        }

        var (localPlan, unavailableReason) = await TryStartLocalTalkAsync(caller, conversationId, ct).ConfigureAwait(false);
        return localPlan ?? CallLaunchPlan.Unavailable(
            !string.IsNullOrWhiteSpace(unavailableReason) ? unavailableReason : "No LiveKit media room or voice model is ready.");
    }

    private bool ShouldUsePeerRoom(
        bool isConversationHost,
        VoiceModePreference preference,
        bool includeIno,
        bool videoEnabled,
        bool liveKitConfigured)
    {
        var isSovereign = IntoChatOSNames.IsSovereignTopology(configuration[IntoChatOSNames.TopologyKey]);
        var useDirectSovereignVoice = isSovereign && isConversationHost && includeIno && !videoEnabled
            && preference is VoiceModePreference.Auto or VoiceModePreference.LocalPipeline;
        return !useDirectSovereignVoice
            && (!isConversationHost || preference == VoiceModePreference.PeerRoom || !includeIno || videoEnabled
                || (preference != VoiceModePreference.LocalPipeline && liveKitConfigured));
    }

    private async Task<CallLaunchPlan> StartPeerRoomAsync(
        BrainId callHost, BrainId conversationBrain, bool isConversationHost, string conversationId,
        bool includeIno, string? roomId, bool videoEnabled, bool liveKitConfigured, CancellationToken ct)
    {
        if (!liveKitConfigured)
        {
            return CallLaunchPlan.Unavailable("LiveKit media server is not configured for video or multi-participant calls.");
        }

        var resolvedRoom = string.IsNullOrWhiteSpace(roomId) ? CallId.Mint().Value : roomId.Trim();
        var agentConversationId = isConversationHost ? conversationId : resolvedRoom;
        if (brains is not null)
        {
            var room = brains.Get<IntoChat.Software.Calls.Contracts.ICallRoom>(IntoChat.Software.Calls.Contracts.ICallRoom.IdOf(callHost, resolvedRoom));
            var existing = await room.GetSnapshotAsync(ct).ConfigureAwait(false);
            if (existing is null || existing.HumanCount == 0)
            {
                await room.ConfigureAsync(
                    agentConversationId, includeIno,
                    videoEnabled ? IntoChat.Software.Calls.Contracts.CallMediaKind.Video : IntoChat.Software.Calls.Contracts.CallMediaKind.Audio, ct).ConfigureAwait(false);
            }
        }

        return CallLaunchPlan.ForPeerRoom(resolvedRoom, includeIno, videoEnabled, callHost.Value, conversationBrain.Value);
    }

    private Task<(bool Reachable, string? Error)> CheckDictationAsync(
        string brainId,
        Voice<ISpeechToTextClient> hear,
        CancellationToken ct)
    {
        if (hear.Client is not { } hearClient)
        {
            return Task.FromResult<(bool, string?)>((false, hear.Unavailable ?? "No speech-to-text model (Hear) is ready."));
        }

        return ProbeDictationAsync(brainId, hearClient, hear.Model, ct);
    }

    private static string? ResolveLocalUnavailableReason(
        Voice<ISpeechToTextClient> hear,
        bool dictationReady,
        bool dictationReachable,
        string? dictationError,
        Voice<ITextToSpeechClient> speak)
    {
        if (!dictationReady) { return hear.Unavailable ?? "No speech-to-text model (Hear) is ready."; }
        if (!dictationReachable) { return $"Speech-to-text did not answer: {dictationError}"; }
        return speak.Client is null ? speak.Unavailable ?? "No text-to-speech model (Speak) is ready." : null;
    }

    private async Task<(bool Ready, string? Reason)> CheckCloudReadinessAsync(string brainId, CancellationToken ct)
    {
        var cloudReady = !string.IsNullOrWhiteSpace(configuration["OpenAI:ApiKey"])
            || !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENAI_API_KEY"));
        if (!cloudReady)
        {
            cloudReady = await HasCloudCredentialsAsync(brainId, ct).ConfigureAwait(false);
        }

        string? cloudReason = cloudReady ? null : "Azure AI Foundry, OpenAI, or Gemini Realtime voice is not configured.";
        if (cloudReady && !string.IsNullOrWhiteSpace(configuration[$"{LiveKitOptions.SectionName}:ServerUrl"]))
        {
            var lk = new LiveKitOptions();
            configuration.GetSection(LiveKitOptions.SectionName).Bind(lk);
            try { lk.EnsureSecureCredentials(); }
            catch (InvalidOperationException ex) { return (false, ex.Message); }
        }

        return (cloudReady, cloudReason);
    }

    private async Task<bool> HasCloudCredentialsAsync(string brainId, CancellationToken ct)
    {
        if (credentials is not null)
        {
            return await HasProviderKeyAsync(credentials, brainId, AiProvider.AzureFoundry, ct).ConfigureAwait(false)
                || await HasProviderKeyAsync(credentials, brainId, AiProvider.OpenAI, ct).ConfigureAwait(false)
                || await HasProviderKeyAsync(credentials, brainId, AiProvider.Google, ct).ConfigureAwait(false);
        }

        return false;
    }

    private async Task<(bool Reachable, string? Error)> ProbeDictationAsync(
        string brainId,
        ISpeechToTextClient client,
        ModelId? model,
        CancellationToken ct)
    {
        try
        {
            using var wav = Pcm16Wav.SilentProbe(16_000);
            await client.GetTextAsync(wav, new SpeechToTextOptions { ModelId = model?.Value }, ct)
                .WaitAsync(ProbeTimeout, ct).ConfigureAwait(false);
            return (true, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogDictationProbeFailed(logger, ex, brainId); }
            return (false, ex.Message);
        }
    }

    private async Task<bool> HasProviderKeyAsync(ICredentialResolver creds, string brainId, AiProvider provider, CancellationToken ct)
    {
        try
        {
            BrainId? brain = BrainId.IsValid(brainId) ? new BrainId(brainId) : null;
            return (await creds.ResolveAsync(brain, provider, ct).ConfigureAwait(false)).IsConfigured;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (logger is not null) { LogCredentialReadinessWarning(logger, ex); }
            return false;
        }
    }

    private async Task<(CallLaunchPlan? Plan, string? UnavailableReason)> TryStartLocalTalkAsync(Caller caller, string conversationId, CancellationToken ct)
    {
        if (!ConversationId.TryParse(conversationId, out var parsedConv)) { return (null, null); }

        var talk = await voiceClients.Talk(caller.Brain.Value, parsedConv, ct).ConfigureAwait(false);
        if (talk.Client is null && talk.Cascaded is null) { return (null, talk.Unavailable); }

        talk.Client?.Dispose();
        talk.Cascaded?.Dispose();
        var (wsTicket, _) = tickets.Issue(caller, parsedConv);
        return (CallLaunchPlan.ForWebSocketTalk($"/ai/talk?conversation={Uri.EscapeDataString(conversationId)}&ticket={Uri.EscapeDataString(wsTicket)}"), null);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Speech-to-text readiness probe failed for brain {BrainId}.")]
    private static partial void LogDictationProbeFailed(ILogger logger, Exception error, string brainId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "checking voice provider credential readiness")]
    private static partial void LogCredentialReadinessWarning(ILogger logger, Exception error);
}
