using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Software.Chat.Contracts;

[GenerateSerializer, Signal("chat.message.posted")]
public sealed record ChatMessagePosted(
    [property: Id(0)] string ConversationId,
    [property: Id(1)] ChatMessageDto Message) : Signal;

[GenerateSerializer, Signal("chat.conversation.changed")]
public sealed record ConversationChanged(
    [property: Id(0)] string ConversationId,
    [property: Id(1)] long Revision) : Signal;

[GenerateSerializer, Signal("chat.history.changed")]
public sealed record ChatHistoryChanged(
    [property: Id(0)] long Revision) : Signal;

[GenerateSerializer, Signal("chat.turn.streamed")]
public sealed record ChatTurnStreamed(
    [property: Id(0)] string ConversationId,
    [property: Id(1)] AgentTurnStreamEvent Event) : Signal;

[GenerateSerializer, Signal("chat.card.answered")]
public sealed record CardAnswered(
    [property: Id(0)] string ConversationId,
    [property: Id(1)] string CardId,
    [property: Id(2)] bool Approved,
    [property: Id(3)] Dictionary<string, string> Fields) : Signal;
