using System.Text.Json.Serialization;

namespace IntoChat.Chat;

public sealed record LoggedEntry(
    long Revision,
    ConversationEntry Entry,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CallSummaryDto? CallSummary = null);

public interface IConversationStore
{
    ValueTask<LoggedEntry> AppendAsync(BrainId brain, ConversationId conversation, long revision, ConversationEntry entry, CancellationToken ct = default);
    ValueTask<LoggedEntry[]> ReadAsync(BrainId brain, ConversationId conversation, long? sinceRevision = null, int? limit = null, CancellationToken ct = default);
    ValueTask<LoggedEntry?> UpdateSaidAsync(BrainId brain, ConversationId conversation, EntryId target, long nextRevision, Func<Said, Said> mutate, CancellationToken ct = default);
}
