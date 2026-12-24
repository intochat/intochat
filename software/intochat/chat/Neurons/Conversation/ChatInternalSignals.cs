using IntoChat.Chat;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Modules.AI.Conversations;

[Signal("chat.internal.begin-slice")]
internal sealed record BeginTurnSliceInternal(string AgentHandle, string? InReplyToId) : Signal;

[Signal("chat.internal.turn-slice")]
internal sealed record TurnSliceInternal(TurnSlice Slice) : Signal;

[Signal("chat.internal.compaction")]
internal sealed record AppendCompactionInternal(string AgentHandle, EntryId UpTo, string SummaryMarkdown) : Signal;

[Signal("chat.internal.tool-call")]
internal sealed record RecordToolCallInternal(string ReplyId, string CallId, string ToolName, string ArgumentsJson) : Signal;

[Signal("chat.internal.tool-result")]
internal sealed record RecordToolResultInternal(string ReplyId, string CallId, string ToolName, string ResultJson, bool Ok) : Signal;

[Signal("chat.internal.gi-receipt")]
internal sealed record AttachGiReceiptInternal(string ReplyId, GiTurnReceipt Receipt) : Signal;
