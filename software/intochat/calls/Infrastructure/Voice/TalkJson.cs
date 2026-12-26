using System.Text.Json.Serialization;

namespace IntoChat.Software.Calls.Infrastructure.Voice;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TalkState), "state")]
[JsonDerivedType(typeof(TalkHeard), "heard")]
[JsonDerivedType(typeof(TalkReply), "reply")]
[JsonDerivedType(typeof(TalkCancel), "cancel")]
[JsonDerivedType(typeof(TalkTool), "tool")]
[JsonDerivedType(typeof(TalkError), "error")]
[JsonDerivedType(typeof(TalkInterrupt), "interrupt")]
[JsonDerivedType(typeof(TalkBargeInAck), "barge_in_ack")]
[JsonDerivedType(typeof(TalkEnd), "end")]
internal abstract record TalkEvent;

internal sealed record TalkState(string State) : TalkEvent;
internal sealed record TalkHeard(string Text) : TalkEvent;
internal sealed record TalkReply(string Text) : TalkEvent;
internal sealed record TalkCancel : TalkEvent;
internal sealed record TalkTool(string CallId, string Name, string Status, string? Label = null) : TalkEvent;
internal sealed record TalkError(string Message) : TalkEvent;
internal sealed record TalkInterrupt : TalkEvent;
internal sealed record TalkBargeInAck : TalkEvent;
internal sealed record TalkEnd : TalkEvent;

internal sealed record SpeechRequest(string Text, string? Voice = null);
internal sealed record TranscriptionResponse(string Text, string Model);
internal sealed record TalkTicketRequest(string Conversation);
internal sealed record TalkTicketResponse(string Ticket, int ExpiresInSeconds);
