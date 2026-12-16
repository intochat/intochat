using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.UI;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Flutter.Conversations;

public enum ThreadTrustPosture
{
    OwnerTrusted = 0,
    CrossBrainShared = 1,
}

public enum ThreadKind
{
    DirectAssistant = 0,
    Squad = 1,
    DirectPerson = 2,
    SharedRoom = 3,
}

public sealed record PinnedScreen(string ScreenType, string ScreenKey);

[NeuronAlias(IConversation.Type), DefaultNeuronType(IConversation.Type), DefaultNeuronKey(DefaultKey), Shareable, Offered, RoomSafe]
public interface IConversation
{
    const string Type = "conversation";
    const string DefaultKey = "main";

    static string KeyOf(ConversationId id) => "conversations/" + id.Value;

    [Shared, ReadOnlyCall, Interleaves]
    async Task<ConversationState> State(CancellationToken ct = default)
    {
        var view = await Read().ConfigureAwait(false);
        return new ConversationState(
            view.Id,
            view.Revision,
            view.Participants,
            view.Entries,
            view.Active,
            view.Runs,
            view.Blocked,
            view.Contexts)
        {
            Replacing = view.Replacing,
            BlockedReason = view.BlockedReason,
            TrustPosture = view.TrustPosture,
            Kind = view.Kind,
            Title = view.Title,
            LeadAgentId = view.LeadAgentId,
            PinnedScreens = view.PinnedScreens,
            PresentAccounts = view.PresentAccounts,
            SeatedAgents = view.SeatedAgents,
            HandoffLimitNotice = view.HandoffLimitNotice,
        };
    }

    [Shared, Interleaves]
    Task<ConversationEntry> PostUserMessage(
        string text,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null,
        CancellationToken ct = default)
        => throw new NotSupportedException();

    [Interleaves]
    Task<ReplyHandle> BeginReply(string agentHandle, string? inReplyToId = null, CancellationToken ct = default)
        => throw new NotSupportedException();

    [Interleaves]
    Task<TurnSlice> BeginTurnSlice(string agentHandle, string? inReplyToId = null, CancellationToken ct = default)
        => throw new NotSupportedException();

    [Interleaves]
    Task StreamDelta(string replyId, string textDelta, CancellationToken ct = default)
        => throw new NotSupportedException();

    [Interleaves]
    Task AppendCompactionCheckpoint(string agentHandle, EntryId upTo, string summaryMarkdown, CancellationToken ct = default)
        => Task.CompletedTask;

    [Interleaves]
    Task CompleteReply(string replyId, UiCardPayload[]? cards = null, string? singleTool = null, CancellationToken ct = default, string? modelId = null)
        => throw new NotSupportedException();

    [Interleaves]
    Task AttachGiReceipt(string replyId, GiTurnReceipt receipt, CancellationToken ct = default)
        => Task.CompletedTask;

    [Interleaves]
    Task FailReply(string replyId, string error, CancellationToken ct = default)
        => Task.CompletedTask;

    [Interleaves]
    Task RecordToolCall(string replyId, string callId, string toolName, string argumentsJson, CancellationToken ct = default)
        => Task.CompletedTask;

    [Interleaves]
    Task RecordToolResult(string replyId, string callId, string toolName, string resultJson, bool ok, CancellationToken ct = default)
        => Task.CompletedTask;

    [Interleaves]
    Task<ConversationEntry> PostReply(
        string agentHandle,
        string text,
        UiCardPayload[]? cards = null,
        CancellationToken ct = default)
        => throw new NotSupportedException();

    Task Rename(string title, CancellationToken ct = default) => Task.CompletedTask;

    Task Archive(bool archived = true, CancellationToken ct = default) => Task.CompletedTask;

    Task Configure(ThreadTrustPosture posture, ThreadKind kind, string? title = null, string? leadAgentId = null);

    /// <summary>Returns the owner run this call started, the same run on a <paramref name="messageId"/> repeat, or null when no owner run starts (a shared thread).</summary>
    [Shared, Interleaves]
    Task<string?> Say(
        string text,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? messageId = null,
        EntryId? replyTo = null);

    [Interleaves] Task Stop();

    [Interleaves] Task<string> Regenerate(EntryId reply);

    [Shared, ReadOnlyCall, Interleaves] Task<ConversationView> Read(long? sinceRevision = null);

    Task Invite(AccountId friend, BrainId? friendBrain = null, Role role = Role.Editor);

    /// <summary>Removes a person from a shared thread. Only the thread's host brain may call it.</summary>
    Task RemoveMember(AccountId account);

    Task Pin(string screenType, string screenKey = "default");

    /// <summary>Sends a command through a pinned [Shareable] screen's Dispatch preserving the authenticated caller and returns its view after.</summary>
    [Shared]
    Task<PublishedView> Act(string screenType, string screenKey, DigitalBrain.UI.Command command);

    [Shared, ReadOnlyCall]
    Task Here();

    [Shared]
    Task Leave();

    [Shared, Interleaves]
    Task React(EntryId target, string emoji, bool remove = false);

    [Shared, Interleaves]
    Task Edit(EntryId target, string text);

    [Shared, Interleaves]
    Task Delete(EntryId target);

    [Interleaves] Task Seat(string agentId, AgentDefinition definition);

    [ReadOnlyCall, Interleaves]
    Task<AgentDefinition?> ReadSeatedAgent(string agentId, CancellationToken ct = default)
        => Task.FromResult<AgentDefinition?>(null);

    [Interleaves] Task Post(string text, string id, Visibility visibility = Visibility.Everyone, string? runId = null);

    [Interleaves] Task Voiced(string heard, string reply, ModelId model, string id);

    [Interleaves]
    Task PostCallSummary(CallSummaryDto summary, string id, CancellationToken ct = default)
        => Task.CompletedTask;

    [Shared, Interleaves]
    Task SetTyping(bool isTyping, CancellationToken ct = default)
        => Task.CompletedTask;

    [Shared, Interleaves]
    Task NotifyCallActivity(string roomId, bool active, bool videoEnabled = false, string? hostBrain = null, CancellationToken ct = default)
        => Task.CompletedTask;

    Task CheckWatchdogAsync(EntryId entryId, CancellationToken ct = default)
        => Task.CompletedTask;
}
