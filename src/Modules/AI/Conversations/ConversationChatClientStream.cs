using System.Runtime.CompilerServices;
using System.Threading.Channels;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Conversations;

internal static class ConversationChatClientStream
{
    private static readonly object Check = new();

    public static async IAsyncEnumerable<ChatResponseUpdate> StreamRunEventsAsync(
        IConversation conversation,
        ChannelReader<object> reader,
        ChannelWriter<object> writer,
        string runId,
        long since,
        Action markCompleted,
        Func<ConversationToolEvent, CancellationToken, Task>? onToolEvent,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await writer.WriteAsync(Check, cancellationToken).ConfigureAwait(false);
        var replyEntry = EntryIds.Reply(runId);
        var emittedLength = 0;
        Said? finalReply = null;
        HashSet<string> startedTools = new(StringComparer.Ordinal), finishedTools = new(StringComparer.Ordinal);

        await foreach (var item in reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            var delta = item as TextDelta;
            if (delta is not null && delta.Entry != replyEntry) { continue; }
            if (delta is null || delta.At > emittedLength)
            {
                var view = await conversation.Read(since).WaitAsync(cancellationToken).ConfigureAwait(false);
                if (view.Revision > since) { since = view.Revision; }
                var ours = view.Entries.Where(e => EntryIds.RunOf(e.Id) == runId).ToArray();
                finalReply = ours.OfType<Said>().LastOrDefault(e => e.Id == replyEntry) ?? finalReply;
                foreach (var entry in ours)
                {
                    await foreach (var toolUpdate in EmitToolEntryUpdatesAsync(entry, startedTools, finishedTools, onToolEvent, cancellationToken).ConfigureAwait(false)) { yield return toolUpdate; }
                }

                if (view.Active is { } active && active.RunId == runId && active.Reply is { Length: > 0 } stored && stored.Length > emittedLength)
                {
                    yield return new ChatResponseUpdate(ChatRole.Assistant, stored[emittedLength..]);
                    emittedLength = stored.Length;
                }
                else if (view.Active is not { RunId: var activeId } || activeId != runId)
                {
                    if (view.Runs.LastOrDefault(r => r.RunId == runId) is { } closed)
                    {
                        var rest = finalReply?.Text ?? closed.Reply;
                        if (rest is { Length: > 0 } && rest.Length > emittedLength) { yield return new ChatResponseUpdate(ChatRole.Assistant, rest[emittedLength..]); }
                        markCompleted();
                        if (finalReply is null && closed.Status is AgentRunStatus.Failed or AgentRunStatus.Interrupted) { throw new InvalidOperationException(closed.Error ?? "Conversation turn failed."); }
                        yield break;
                    }
                }
            }

            if (TrySliceDelta(delta, emittedLength, out var slice, out var nextLength))
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, slice);
                emittedLength = nextLength;
            }
        }
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> EmitToolEntryUpdatesAsync(
        ConversationEntry entry, HashSet<string> startedTools, HashSet<string> finishedTools,
        Func<ConversationToolEvent, CancellationToken, Task>? onToolEvent,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (entry is Called c && startedTools.Add(c.Id.Value))
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"Using {c.Tool} {c.ArgsJson}")]);
            if (onToolEvent is not null) { await onToolEvent(new ConversationToolEvent(EntryIds.CallOf(c.Id) ?? c.Id.Value, c.Tool, "running", ConversationChatClient.FormatToolLabel(c.Tool)), cancellationToken).ConfigureAwait(false); }
        }
        else if (entry is Returned r && finishedTools.Add(r.Id.Value))
        {
            if (!r.Ok) { yield return new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent($"{r.Tool} failed: {r.ResultJson}")]); }
            if (onToolEvent is not null) { await onToolEvent(new ConversationToolEvent(EntryIds.CallOf(r.Id) ?? r.Id.Value, r.Tool, r.Ok ? "done" : "failed", ConversationChatClient.FormatToolLabel(r.Tool)), cancellationToken).ConfigureAwait(false); }
        }
    }

    private static bool TrySliceDelta(TextDelta? delta, int emittedLength, out string slice, out int nextLength)
    {
        if (delta is not null && delta.At <= emittedLength && delta.At + delta.Delta.Length > emittedLength)
        {
            slice = delta.At == emittedLength ? delta.Delta : delta.Delta[(emittedLength - delta.At)..];
            nextLength = delta.At + delta.Delta.Length;
            return slice.Length > 0;
        }

        slice = string.Empty;
        nextLength = emittedLength;
        return false;
    }
}
