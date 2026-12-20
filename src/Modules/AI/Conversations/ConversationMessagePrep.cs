using DigitalBrain;
using DigitalBrain.UI;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.AI.Conversations;

internal sealed class ConversationMessagePrep(
    TimeProvider clock,
    string defaultAgentId,
    Func<string?, Task<string>> maskAsync,
    Func<Task> enforceTrialPolicyAsync,
    Func<ConversationId, SharedThreadAttachments> attachments)
{
    public async Task<(ConversationState? NextState, ConversationEntry Entry, UserMessagePosted? Signal, string? Activity)> PrepareUserMessageAsync(
        ConversationState state, ConversationId convId, string author, bool isSameBrain, BrainId callerBrain,
        string text, AttachmentRef[]? attachmentsList, string? clientMessageId, EntryId? replyTo, int maxSayChars, ModelId? model = null)
    {
        var isShared = state.TrustPosture == ThreadTrustPosture.CrossBrainShared;
        var normalized = isShared ? (text?.Trim() ?? string.Empty) : (text ?? string.Empty);
        ValidateUserMessageInput(normalized, attachmentsList, maxSayChars);
        var speaker = new Participant.Human(new AccountId(author));
        var cleanMsgId = string.IsNullOrWhiteSpace(clientMessageId) ? null : clientMessageId.Trim();
        if (cleanMsgId is not null && ConversationLog.SaidWithMessageId(state.Log, cleanMsgId, speaker) is { } existing)
        {
            return (null, existing, null, null);
        }

        if (!isShared) { await enforceTrialPolicyAsync(); }
        var sanitized = await SanitizeAttachmentsAsync(convId, state, attachmentsList, isShared, isSameBrain, callerBrain);
        var masked = string.IsNullOrEmpty(normalized) ? string.Empty : await maskAsync(normalized);
        var entry = new Said(EntryIds.Said(Guid.NewGuid().ToString("N")), speaker, clock.GetUtcNow(), masked,
            Sender: new SenderIdentity(author, author, isShared && !isSameBrain ? SenderKind.Human : SenderKind.Self),
            Attachments: sanitized, MessageId: cleanMsgId, ReplyTo: replyTo);
        var next = state with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(state.Participants, speaker), Log = ConversationLog.Append(state.Log, state.Revision + 1, entry), HandoffLimitNotice = null };
        var signal = new UserMessagePosted(convId, entry.Id, masked, author, state.TrustPosture, state.Revision + 1, sanitized, cleanMsgId,
            SharedRoomAgentPolicy.ExtractMentions(masked).FirstOrDefault(), model is { Value.Length: > 0 } m ? m.Value.Trim() : null);
        return (next, entry, signal, ConversationSupport.SummarizePrompt(masked, sanitized));
    }

    public (ConversationState NextState, ConversationEntry Entry, AssistantReplyPosted? Signal) PrepareAssistantReply(
        ConversationState state, ConversationId convId, string replyId, EntryId entryId, string agentHandle,
        string maskedText, ModelId? model, Visibility visibility, UiCardPayload[]? cards, EntryId? replaces)
    {
        var now = clock.GetUtcNow();
        var displayName = state.Agents.FirstOrDefault(a => string.Equals(a.AgentId, agentHandle, StringComparison.OrdinalIgnoreCase))?.Definition.DisplayName
            ?? (state.TrustPosture == ThreadTrustPosture.CrossBrainShared ? SharedRoomAgentPolicy.DefaultRoomDisplayName : agentHandle);
        var assistant = new Participant.Assistant(agentHandle);
        var entry = new Said(entryId, assistant, now, maskedText, model, replaces, new SenderIdentity(agentHandle, displayName, SenderKind.Agent, state.TrustPosture == ThreadTrustPosture.CrossBrainShared), Visible: visibility);
        var run = (state.ActiveRun is { RunId: var activeId } && activeId == replyId ? state.ActiveRun : new AgentRun(replyId, AgentRunStatus.Completed, "", now)) with
        {
            Status = AgentRunStatus.Completed,
            EndedAt = now,
            Reply = maskedText,
            Posted = entryId.Value.StartsWith("post/", StringComparison.Ordinal),
        };
        var next = state with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(state.Participants, assistant), Log = ConversationLog.Append(state.Log, state.Revision + 1, [.. ConversationSupport.BuildCardEntries(cards, replyId, assistant, now), entry]), ActiveRun = null, Replacing = null, Runs = ConversationSupport.KeepRun(state.Runs, run) };
        var signal = visibility == Visibility.Everyone ? new AssistantReplyPosted(convId, entryId, replyId, agentHandle, maskedText, state.Revision + 1, cards) : null;
        return (next, entry, signal);
    }

    public async Task<(ConversationState NextState, UserMessagePosted UserSignal, AssistantReplyPosted ReplySignal, string Activity)?> PrepareVoicedAsync(
        ConversationState state, ConversationId convId, AccountId account, string heard, string reply, ModelId model, string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(heard);
        ArgumentException.ThrowIfNullOrWhiteSpace(reply);
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (string.IsNullOrWhiteSpace(model.Value)) { throw new ArgumentException("Voice exchange requires a model id.", nameof(model)); }
        var heardId = EntryIds.Heard(id);
        var spokenId = EntryIds.Spoken(id);
        if (state.Log.Any(item => item.Entry.Id == heardId || item.Entry.Id == spokenId)) { return null; }

        var (maskedHeard, maskedReply) = (await maskAsync(heard), await maskAsync(reply));
        var now = clock.GetUtcNow();
        var speaker = new Participant.Human(account);
        var agentId = state.Agents.FirstOrDefault()?.AgentId ?? defaultAgentId;
        var assistant = new Participant.Assistant(agentId);
        var hEntry = new Said(heardId, speaker, now, maskedHeard, Sender: new SenderIdentity(account.Value, account.Value, SenderKind.Self));
        var sEntry = new Said(spokenId, assistant, now, maskedReply, model, Sender: new SenderIdentity(agentId, state.Agents.FirstOrDefault()?.Definition.DisplayName ?? agentId, SenderKind.Agent));
        var next = state with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(state.Participants, speaker, assistant), Log = ConversationLog.Append(state.Log, state.Revision + 1, hEntry, sEntry) };
        return (next, new UserMessagePosted(convId, heardId, maskedHeard, account.Value, state.TrustPosture, state.Revision + 1),
            new AssistantReplyPosted(convId, spokenId, "voice/" + id, agentId, maskedReply, state.Revision + 1), maskedHeard);
    }

    public static ConversationState? PrepareSeat(ConversationState state, string agentId, AgentDefinition definition, bool humanPresent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(agentId);
        AgentDefinitionRules.Validate(definition);
        var trimmed = agentId.Trim();
        var norm = AgentDefinitionRules.Normalize(definition);
        if (norm.Responder is not null && !humanPresent) { throw new UnauthorizedAccessException("Only a person in person may seat an external responder."); }
        if (state.TrustPosture == ThreadTrustPosture.CrossBrainShared)
        {
            norm = SharedRoomAgentPolicy.Confine(norm, state.Title);
            SharedRoomAgentPolicy.AssertConfined(norm);
        }

        var idx = Array.FindIndex(state.Agents, a => string.Equals(a.AgentId, trimmed, StringComparison.Ordinal));
        if (idx >= 0 && AgentDefinitionRules.AreEqual(state.Agents[idx].Definition, norm)) { return null; }
        var agents = state.Agents.ToList();
        var seated = new SeatedAgent(trimmed, norm);
        if (idx >= 0) { agents[idx] = seated; } else { agents.Add(seated); }
        return state with { PostureLocked = true, Participants = ConversationSupport.WithParticipants(state.Participants, new Participant.Assistant(trimmed)), Agents = [.. agents] };
    }

    private static void ValidateUserMessageInput(string normalized, AttachmentRef[]? attachmentsList, int maxSayChars)
    {
        var hasAttachments = attachmentsList is { Length: > 0 };
        if (hasAttachments) { AttachmentValidator.ValidateTurnAttachments(attachmentsList!); }
        if (!hasAttachments && string.IsNullOrWhiteSpace(normalized)) { throw new ArgumentException($"Message text must contain 1 to {maxSayChars} characters."); }
        if (normalized.Length > maxSayChars) { throw new ArgumentOutOfRangeException(nameof(normalized), $"Message text must contain 1 to {maxSayChars} characters."); }
    }

    private Task<AttachmentRef[]?> SanitizeAttachmentsAsync(ConversationId convId, ConversationState state, AttachmentRef[]? attachmentsList, bool isShared, bool isSameBrain, BrainId callerBrain)
        => attachmentsList is not { Length: > 0 } ? Task.FromResult<AttachmentRef[]?>(null)
            : isShared ? (isSameBrain ? attachments(convId).SealForMembers(attachmentsList, state.Members) : attachments(convId).ReceiveForeign(attachmentsList, callerBrain)).ContinueWith<AttachmentRef[]?>(static t => t.Result, TaskContinuationOptions.ExecuteSynchronously)
            : attachments(convId).Sanitize(attachmentsList).ContinueWith<AttachmentRef[]?>(static t => t.Result, TaskContinuationOptions.ExecuteSynchronously);
}
