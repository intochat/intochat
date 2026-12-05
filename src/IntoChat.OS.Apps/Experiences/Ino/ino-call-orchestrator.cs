using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Calls;
using IntoChat.OS.Modules.Flutter.Conversations;

// Behavior script for 1:1 and group cloud calls (Me + Friends + Ino).
// 1. Logs every spoken utterance into the backing IConversation via RecordCallUtterance
//    (writing EntryIds.Heard("call-...") so it never double-triggers ino-router or watchdog).
// 2. Decides when Ino speaks on top of neurons:
//    - If HandledByRealtime is true, returns early (already spoken by OpenAI Realtime).
//    - Queries durable ICallRoom.ShouldInoRespond (1:1 always responds; group requires wake-word or PushToAsk).
//    - Runs ExecuteTurnAsync and publishes CallReplySpoken.
await foreach (var ev in Brain.On<CallTranscriptSpoken>(ct: ct))
{
    var spoken = ev.Signal;
    var text = spoken.Transcript?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(text)) { continue; }

    var turnId = string.IsNullOrWhiteSpace(spoken.TurnId)
        ? $"{spoken.RoomId}-{ev.Sequence}"
        : spoken.TurnId.Trim();

    var conversation = Brain.Get<IConversation>(spoken.ConversationKey);
    await conversation.RecordCallUtterance(spoken.SpeakerName, text, turnId, ct);

    if (spoken.HandledByRealtime)
    {
        continue;
    }

    var shouldRespond = await Brain.Get<ICallRoom>(spoken.RoomId).ShouldInoRespond(
        text,
        spoken.PushToAsk,
        fallbackHumanCount: spoken.HumanCount,
        ct: ct);
    if (!shouldRespond)
    {
        continue;
    }

    var prompt = $"[Call {spoken.RoomId} | {spoken.SpeakerName}]: {text}";
    var messageId = $"call-{spoken.RoomId.Trim().Replace('/', '-')}-{turnId.Trim().Replace('/', '-')}/user";
    var outcome = await Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
        new AgentTurnRequest("ino", spoken.ConversationKey, prompt, messageId),
        ct);

    if (outcome.Succeeded)
    {
        var view = await conversation.Read();
        var replyText = view.Entries.OfType<Said>()
            .LastOrDefault(static e => !e.Deleted && e.By is Participant.Assistant)?.Text ?? string.Empty;
        await Brain.Publish(new CallReplySpoken(spoken.RoomId, spoken.ConversationKey, replyText, turnId), ct);
    }
}
