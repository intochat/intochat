using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal sealed record LiveKitVoiceSetupResult(
    LiveKitAudioBridge AudioBridge,
    LiveKitAudioEgressPipeline Egress,
    CascadedVoicePipeline? CascadedPipeline,
    Voice<ITextToSpeechClient>? GroupSpeak,
    CascadedBrainResponder? CascadedResponder,
    IRealtimeClient? RealtimeClient,
    IRealtimeClientSession? RealtimeSession,
    TalkToolDispatcher? Tools,
    RealtimeVoiceTurnEngine? TurnEngine);

internal static class LiveKitSessionSetup
{
    internal static (string ConvKey, ConversationId ParsedConv, IConversation Slot) ResolveConversation(
        INeuronProxies neuronProxies, BrainId hostBrain, string rawConvId)
    {
        var convKey = CallTargetResolver.NormalizeConversationKey(rawConvId, hostBrain.Value);
        var rawShort = convKey.StartsWith("conversations/", StringComparison.OrdinalIgnoreCase) ? convKey["conversations/".Length..] : convKey;
        if (!ConversationId.TryParse(rawShort, out var parsedConv)) { _ = ConversationId.TryParse("main", out parsedConv); }
        return (convKey, parsedConv, neuronProxies.Get<IConversation>(new NeuronId(hostBrain, IConversation.Type, convKey)));
    }

    internal static async Task<LiveKitVoiceSetupResult> SetupVoiceAsync(
        InoLiveKitSessionHost host, InoLiveKitSessionHost.ActiveSession active, BrainId hostBrain, CallId roomId,
        string convKey, IConversation convSlot, TalkVoice talk, CallVoicePreferences? voicePreferences,
        VoiceLocalePolicy locale, ConversationFloor floor, CallRecord callRecord, LiveKitRoomParticipantTracker tracker,
        LiveKitTranscriptWriter transcripts, RoomDataChannelEventSink eventSink, IVoiceClients voiceClients,
        INeuronProxies neuronProxies, IIntoChatOSBrains brains, EdgeAuthority edge, TimeProvider clock,
        ILogger logger, NeuronSurface? surface, Func<string?> lastUtterance, CancellationToken ct)
    {
        tracker.Session.Assistant = AssistantPresence.Answering;
        var rawVoice = !string.IsNullOrWhiteSpace(voicePreferences?.Voice)
            ? VoiceSettings.NormalizeVoicePersona(voicePreferences.Voice)
            : await VoiceSettings.ReadVoicePersonaAsync(neuronProxies, hostBrain, ct, logger).ConfigureAwait(false);
        var audioBridge = await LiveKitAudioBridge.CreateAndPublishAsync(
            active.Room, $"{host.AgentIdentity}-audio", InoLiveKitSessionHost.OutputSampleRate, clock, logger, ct: ct).ConfigureAwait(false);
        var egress = new LiveKitAudioEgressPipeline(audioBridge, active.Room, host.EventTopic, logger);

        var (cascadedPipeline, groupSpeak, cascadedResponder) = await AttachCascadedAsync(
            host, hostBrain, convSlot, talk, rawVoice, egress, eventSink, transcripts, voiceClients, brains, callRecord, clock, logger, ct).ConfigureAwait(false);
        if (talk.Client is null)
        {
            return new LiveKitVoiceSetupResult(audioBridge, egress, cascadedPipeline, groupSpeak, cascadedResponder, null, null, null, null);
        }

        var (realtimeClient, realtimeSession, tools, turnEngine) = await AttachRealtimeAsync(
            host, hostBrain, roomId, convKey, convSlot, talk, rawVoice, locale, floor, callRecord,
            tracker, transcripts, eventSink, egress, neuronProxies, brains, edge, clock, logger, surface, lastUtterance, ct).ConfigureAwait(false);
        return new LiveKitVoiceSetupResult(
            audioBridge, egress, cascadedPipeline, groupSpeak, cascadedResponder, realtimeClient, realtimeSession, tools, turnEngine);
    }

    private static async Task<(CascadedVoicePipeline? Pipeline, Voice<ITextToSpeechClient>? GroupSpeak, CascadedBrainResponder? Responder)> AttachCascadedAsync(
        InoLiveKitSessionHost host, BrainId hostBrain, IConversation convSlot, TalkVoice talk, string? rawVoice,
        LiveKitAudioEgressPipeline egress, RoomDataChannelEventSink eventSink, LiveKitTranscriptWriter transcripts,
        IVoiceClients voiceClients, IIntoChatOSBrains brains, CallRecord callRecord, TimeProvider clock, ILogger logger, CancellationToken ct)
    {
        if (talk.Cascaded is { } cascaded)
        {
            var responder = new CascadedBrainResponder(
                host.AgentIdentity, host.AgentDisplayName, cascaded.OpenChatAsync, cascaded.Speak,
                egress, eventSink, transcripts, callRecord, clock, rawVoice, logger);
            return (cascaded, null, responder);
        }

        var speakVoice = await voiceClients.Speak(hostBrain.Value, ct).ConfigureAwait(false);
        if (speakVoice.Client is null) { return (null, null, null); }
        var groupResponder = new CascadedBrainResponder(
            host.AgentIdentity, host.AgentDisplayName,
            (onTool, _) => Task.FromResult<IChatClient>(new Conversations.ConversationChatClient(
                convSlot, brains.Open(hostBrain.Value),
                onTool is null ? null : (ev, token) => onTool(new TalkTool(ev.Id, ev.Name, ev.Status, ev.Label), token))),
            speakVoice.Client, egress, eventSink, transcripts, callRecord, clock, rawVoice, logger);
        return (null, speakVoice, groupResponder);
    }

    private static async Task<(IRealtimeClient Client, IRealtimeClientSession Session, TalkToolDispatcher Tools, RealtimeVoiceTurnEngine Engine)> AttachRealtimeAsync(
        InoLiveKitSessionHost host, BrainId hostBrain, CallId roomId, string convKey, IConversation convSlot,
        TalkVoice talk, string? rawVoice, VoiceLocalePolicy locale, ConversationFloor floor, CallRecord callRecord,
        LiveKitRoomParticipantTracker tracker, LiveKitTranscriptWriter transcripts, RoomDataChannelEventSink eventSink,
        LiveKitAudioEgressPipeline egress, INeuronProxies neuronProxies, IIntoChatOSBrains brains, EdgeAuthority edge,
        TimeProvider clock, ILogger logger, NeuronSurface? surface, Func<string?> lastUtterance, CancellationToken ct)
    {
        var client = talk.Client!;
        var resolvedVoice = ResolveProviderVoice(talk.Model, rawVoice);
        var curatedTools = await VoiceContextAssembler.BuildVoiceToolsAsync(neuronProxies, hostBrain, convKey, surface, edge, logger, ct).ConfigureAwait(false);
        var instructions = await VoiceContextAssembler.BuildInstructionsAsync(
            neuronProxies, hostBrain, convSlot, host.AgentDisplayName, tracker.Session.IsSoloOwnerCall, logger, ct, locale, edge).ConfigureAwait(false);
        var options = TalkEndpoint.BuildSessionOptions(talk, resolvedVoice, instructions, curatedTools, false, locale.IsoCode);
        var session = await client.CreateSessionAsync(options, ct).ConfigureAwait(false);

        var tools = new TalkToolDispatcher(
            (ev, token) => LiveKitAudioEgressPipeline.ForwardTalkEventAsync(eventSink, ev, token),
            session,
            (req, token, onTool) => TalkToolDispatcher.ExecuteBrainTurnAsync(convSlot, brains, hostBrain.Value, req, token, onTool),
            logger,
            curatedTools: curatedTools.OfType<AIFunction>()
                .Where(static f => !string.Equals(f.Name, TalkToolDispatcher.BrainTurnToolName, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static f => f.Name, StringComparer.OrdinalIgnoreCase),
            allowPrivateOwnerTools: speakerId => CallTurnPolicy.MayUseOwnerTools(tracker.Session, speakerId));

        var engine = new RealtimeVoiceTurnEngine(
            roomId, host.AgentIdentity, host.AgentDisplayName, convSlot, talk, session,
            egress, eventSink, transcripts, tools, callRecord, clock, logger, lastUtterance, floor: floor);
        return (client, session, tools, engine);
    }

    private static string? ResolveProviderVoice(ModelId? model, string? rawVoice)
    {
        var card = model is { Value.Length: > 0 } ? KnownModels.Find(model.Value.Value) : null;
        return card?.Provider == AiProvider.Google ? rawVoice : VoiceSettings.ResolveOpenAiRealtimeVoice(rawVoice);
    }
}
