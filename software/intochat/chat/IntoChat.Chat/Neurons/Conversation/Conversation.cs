using IntoChat.Chat;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.AI.Models;

namespace IntoChat.Modules.AI.Conversations;

internal sealed class Conversation(ConversationId id, ConversationState state)
{
    public ConversationId Id { get; } = id;
    public ConversationState State { get; private set; } = state;

    public ConversationState Rename(string? title)
    {
        State = State with { Title = Threads.ValidTitle(title) };
        return State;
    }

    public ConversationState SetArchived(bool archived)
    {
        State = State with { Archived = archived };
        return State;
    }

    public (LoggedEntry Entry, UserMessagePosted Signal) PostUserMessage(
        Participant.Human author,
        string text,
        DateTimeOffset now,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (State.Archived)
        {
            throw new InvalidOperationException("Cannot post to an archived conversation.");
        }

        var nextRevision = State.Revision + 1;
        var entry = new Said(
            EntryIds.Said(Guid.NewGuid().ToString("N")),
            author,
            now,
            text,
            MessageId: clientMessageId,
            Attachments: attachments);
        State = State with
        {
            PostureLocked = true,
            Revision = nextRevision,
            Participants = ConversationSupport.WithParticipants(State.Participants, author),
        };
        var signal = new UserMessagePosted(Id, entry.Id, text, author.Account.Value, State.TrustPosture, nextRevision)
        {
            ModelId = model?.Value,
            Attachments = attachments,
        };
        return (new LoggedEntry(nextRevision, entry), signal);
    }

    public AgentRun StartRun(string runId, string prompt, DateTimeOffset now, string? traceId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runId);
        if (State.ActiveRun is { Status: AgentRunStatus.Running } existing)
        {
            throw new InvalidOperationException($"Run '{existing.RunId}' is already active.");
        }

        var run = new AgentRun(runId, AgentRunStatus.Running, prompt, now) { TraceId = traceId };
        State = State with { PostureLocked = true, ActiveRun = run, Revision = State.Revision + 1 };
        return run;
    }

    public AgentRun? StopRun(DateTimeOffset now, string? partialReply = null)
    {
        if (State.ActiveRun is not { Status: AgentRunStatus.Running } open)
        {
            return null;
        }

        var stopped = open with { Status = AgentRunStatus.Cancelled, EndedAt = now, Error = null, Reply = partialReply ?? open.Reply };
        State = State with
        {
            ActiveRun = null,
            Replacing = null,
            Revision = State.Revision + 1,
            CancelledRunIds = AgentRunLifecycle.RememberTombstone(State.CancelledRunIds, open.RunId),
            Runs = ConversationSupport.KeepRun(State.Runs, stopped),
        };
        return stopped;
    }
}
