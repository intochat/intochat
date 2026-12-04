using DigitalBrain;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Conversations;

// Behavior script for 1:1 and group cloud calls (Me + Friends + Ino).
// 1. Logs every spoken utterance into the backing IConversation so voice turns appear in chat.
// 2. Decides when Ino speaks on top of neurons:
//    - 1:1 call (HumanCount <= 1): Ino responds to every utterance.
//    - Group call (HumanCount >= 2): Ino stays silent on friend banter unless addressed
//      by wake-word ("hey ino", "ino,", "ino ", "@ino") or PushToAsk.
await foreach (var ev in Brain.On<CallTranscriptSpoken>(ct: ct))
{
    var spoken = ev.Signal;
    var text = spoken.Transcript?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(text)) { continue; }

    var speakerLine = $"[Voice · {spoken.SpeakerName}]: {text}";
    await Brain.Get<IConversation>(spoken.ConversationKey).PostUserMessage(
        speakerLine,
        clientMessageId: $"call-{spoken.RoomId}-{ev.Sequence}",
        ct: ct);

    var room = new CallRoom(CallId.From(spoken.RoomId), spoken.ConversationKey);
    for (var i = 0; i < spoken.HumanCount; i++)
    {
        room.Join(new Participant(ParticipantId.From($"human-{i}"), $"Human {i}", ParticipantKind.Human));
    }

    if (!room.ShouldInoRespond(text, spoken.PushToAsk))
    {
        continue;
    }

    var prompt = $"[Call {spoken.RoomId} | {spoken.SpeakerName}]: {text}";
    await Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
        new AgentTurnRequest("ino", spoken.ConversationKey, prompt, $"call/{spoken.RoomId}/{ev.Sequence}"), ct);
}
