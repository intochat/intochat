using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal sealed record ChatWorkspaceCommandHost(
    BrainId OwnBrain,
    string OwnerAccount,
    Func<DateTimeOffset> UtcNow,
    Func<IThreadDirectory> Threads,
    Func<IFriends> Friends,
    Func<IUserSettings?> UserSettings,
    Func<NeuronId, IConversation> Conversation,
    Func<string, Task> SetActiveThreadAsync,
    Func<string, string?, Task> EmitShelfChangedAsync,
    Action<string, string, bool> RecordTyping,
    ILogger Logger,
    Func<IResonanceField?>? ResonanceField = null,
    Func<IBrainMemory?>? BrainMemory = null);

/// <summary>
/// CQRS command service for <see cref="ChatWorkspaceNeuron"/>: unified messaging, thread lifecycle,
/// DM/room creation, <c>ClearTodaySessions</c> (preserving <c>main</c>/pinned/favourites), model switching,
/// and typing/presence updates.
/// </summary>
internal static class ChatWorkspaceCommandService
{
    public static async Task<ChatSendResultDto> SendMessageAsync(
        ChatWorkspaceCommandHost host,
        string threadId,
        string text,
        ModelId? model,
        AttachmentRef[]? attachments,
        string? clientMessageId,
        string? replyToEntryId,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var dir = host.Threads();
        var entry = await dir.Get(cleanId).ConfigureAwait(true);
        if (entry is null && !NeuronId.TryParse(cleanId, out _))
        {
            entry = await dir.Open(cleanId).ConfigureAwait(true);
        }

        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry);
        var conv = host.Conversation(convId);

        var mentions = ChatMentionAndEmbedParser.ParseMentions(text);
        if (entry is null || entry.TrustPosture == ThreadTrustPosture.OwnerTrusted || mentions.MentionsIno)
        {
            if (entry is null || entry.TrustPosture == ThreadTrustPosture.OwnerTrusted)
            {
                await EnsureAssistantSeatedAsync(host, conv, model).ConfigureAwait(true);
            }
        }

        EntryId? replyTo = string.IsNullOrWhiteSpace(replyToEntryId) ? null : new EntryId(replyToEntryId.Trim());
        var runId = await conv.Say(text, model, attachments, clientMessageId, replyTo).ConfigureAwait(true);
        var view = await conv.Read().ConfigureAwait(true);

        if ((entry is null || entry.IsHost) && model is { Value.Length: > 0 } m)
        {
            await dir.SetModel(cleanId, m.Value).ConfigureAwait(true);
        }

        await host.SetActiveThreadAsync(cleanId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("message-sent", cleanId).ConfigureAwait(true);
        return new ChatSendResultDto(cleanId, runId, view.Revision, model?.Value ?? entry?.ModelChoice);
    }

    public static async Task EditMessageAsync(ChatWorkspaceCommandHost host, string threadId, string entryId, string text, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        await conv.Edit(new EntryId(entryId.Trim()), text).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("message-edited", threadId).ConfigureAwait(true);
    }

    public static async Task DeleteMessageAsync(ChatWorkspaceCommandHost host, string threadId, string entryId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        await conv.Delete(new EntryId(entryId.Trim())).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("message-deleted", threadId).ConfigureAwait(true);
    }

    public static async Task ReactMessageAsync(ChatWorkspaceCommandHost host, string threadId, string entryId, string emoji, bool remove, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(entryId);
        ArgumentException.ThrowIfNullOrWhiteSpace(emoji);
        var cleanEntryId = new EntryId(entryId.Trim());
        var cleanEmoji = emoji.Trim();
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        await conv.React(cleanEntryId, cleanEmoji, remove).ConfigureAwait(true);
        if (!remove)
        {
            await DispatchReactionCognitiveFeedbackAsync(host, conv, threadId, cleanEntryId, cleanEmoji, ct).ConfigureAwait(true);
        }
        await host.EmitShelfChangedAsync("message-reacted", threadId).ConfigureAwait(true);
    }

    private static async Task DispatchReactionCognitiveFeedbackAsync(
        ChatWorkspaceCommandHost host,
        IConversation conv,
        string threadId,
        EntryId targetId,
        string emoji,
        CancellationToken ct)
    {
        var isPositive = emoji is "👍" or "👍🏻" or "👍🏼" or "👍🏽" or "👍🏾" or "👍🏿" or "+1";
        var isNegative = emoji is "❌" or "👎" or "👎🏻" or "👎🏼" or "👎🏽" or "👎🏾" or "👎🏿" or "-1";
        var isMemoryPin = emoji is "🧠";
        if (!isPositive && !isNegative && !isMemoryPin)
        {
            return;
        }

        Said? targetSaid = null;
        try
        {
            var view = await conv.Read().ConfigureAwait(true);
            targetSaid = view.Entries.OfType<Said>().FirstOrDefault(s => s.Id == targetId && !s.Deleted);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Skipping cognitive reaction read for '{EntryId}'.", targetId.Value);
        }

        if (targetSaid is null)
        {
            return;
        }

        var cleanThread = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        if ((isPositive || isNegative) && targetSaid.By is Participant.Assistant)
        {
            var score = isPositive ? 1.0f : -1.0f;
            var status = isPositive ? "ConfirmedPositive" : "InhibitedNegative";
            var turnId = targetSaid.GiReceipt?.TurnId is { Length: > 0 } existingTurn
                ? existingTurn
                : (EntryIds.RunOf(targetId) ?? targetId.Value);

            var baseReceipt = targetSaid.GiReceipt ?? new GiTurnReceipt
            {
                TurnId = turnId,
                TimestampUtc = host.UtcNow(),
                Confidence = isPositive ? 1.0 : 0.1,
            };
            var updatedReceipt = baseReceipt with { OutcomeStatus = status };

            try
            {
                await conv.AttachGiReceipt(turnId, updatedReceipt, ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                host.Logger.LogDebug(error, "Optional AttachGiReceipt reaction sync skipped for '{EntryId}'.", targetId.Value);
            }

            if (host.ResonanceField?.Invoke() is { } resonance)
            {
                try
                {
                    var tied = baseReceipt.WokenZettelIds is { Length: > 0 } z ? z : baseReceipt.ActiveSkillIds;
                    var primaryKnot = $"turn:{cleanThread}:{turnId}";
                    await resonance.Observe(
                        new KnotObservation(
                            PrimaryKnotId: primaryKnot,
                            Modality: KnotModality.Text,
                            ContentCasSha256: null,
                            EnvironmentAnchor: $"conversations/{cleanThread}",
                            TiedKnotIds: tied ?? [],
                            OutcomeScore: score,
                            Summary: targetSaid.Text.Length <= 240 ? targetSaid.Text : targetSaid.Text[..240]),
                        ct).ConfigureAwait(true);

                    if (isNegative && tied is { Length: > 0 })
                    {
                        await resonance.Inhibit(
                            new KnotInhibition(
                                TriggerKnotId: primaryKnot,
                                RetiredKnotIds: tied,
                                Weight: -1.0f,
                                Reason: $"User reacted {emoji} on entry {targetId.Value}."),
                            ct).ConfigureAwait(true);
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    host.Logger.LogDebug(error, "Optional IResonanceField reaction feedback skipped.");
                }
            }
        }

        if (isMemoryPin && !string.IsNullOrWhiteSpace(targetSaid.Text) && host.BrainMemory?.Invoke() is { } memory)
        {
            try
            {
                await memory.RememberFactOrRule(
                    subject: $"chat:{cleanThread}",
                    text: targetSaid.Text.Trim(),
                    kind: "fact",
                    scope: "owner",
                    importance: 8,
                    ct: ct).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                host.Logger.LogDebug(error, "Optional IBrainMemory pin skipped for '{EntryId}'.", targetId.Value);
            }
        }
    }

    public static async Task StopRunAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        await conv.Stop().ConfigureAwait(true);
    }

    public static async Task<string> RegenerateReplyAsync(ChatWorkspaceCommandHost host, string threadId, string replyEntryId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(replyEntryId);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        return await conv.Regenerate(new EntryId(replyEntryId.Trim())).ConfigureAwait(true);
    }

    public static async Task<ChatThreadSummaryDto> CreateInoSessionAsync(
        ChatWorkspaceCommandHost host,
        string? title,
        ModelId? model,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var id = "c-" + Guid.NewGuid().ToString("N");
        var cleanTitle = string.IsNullOrWhiteSpace(title) ? Threads.NewChat : Threads.ValidTitle(title);
        var dir = host.Threads();
        var entry = await dir.Create(id, cleanTitle, ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant).ConfigureAwait(true);

        if (model is { Value.Length: > 0 } m)
        {
            await dir.SetModel(entry.Id, m.Value).ConfigureAwait(true);
            entry = entry with { ModelChoice = m.Value };
        }

        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, entry.Id, entry);
        var conv = host.Conversation(convId);
        await conv.Configure(ThreadTrustPosture.OwnerTrusted, ThreadKind.DirectAssistant, cleanTitle, InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true);
        await EnsureAssistantSeatedAsync(host, conv, model, forceReseat: true).ConfigureAwait(true);

        await dir.Open(entry.Id).ConfigureAwait(true);
        await host.SetActiveThreadAsync(entry.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("session-created", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> CreateDmAsync(
        ChatWorkspaceCommandHost host,
        AccountId friendAccount,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(friendAccount.Value);

        var friends = await host.Friends().List().ConfigureAwait(true);
        var friend = friends.FirstOrDefault(f =>
            string.Equals(f.Account.Value, friendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(f.Brain.Value, friendAccount.Value.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new KeyNotFoundException($"Friend '{friendAccount.Value}' was not found.");

        var dir = host.Threads();
        var existingPage = await dir.List(archived: false, skip: 0, take: Threads.MaxPage, kind: ThreadKind.DirectPerson).ConfigureAwait(true);
        var existingId = FriendsDomain.ResolveDirectThreadId(host.OwnBrain, friend, existingPage.Entries);
        if (!string.IsNullOrWhiteSpace(existingId)
            && existingPage.Entries.FirstOrDefault(e => string.Equals(e.Id, existingId, StringComparison.Ordinal)) is { } existingEntry)
        {
            // Adopt the thread into the roster link once, so the next read does not have to match a title.
            var adopted = existingEntry.Thread is { } existingThread
                ? ThreadRef.From(existingThread)
                : ThreadRef.Local(host.OwnBrain, existingEntry.Id);
            await host.Friends().LinkDirectThread(friend.Account, adopted.ToWire());
            await dir.Open(existingEntry.Id).ConfigureAwait(true);
            await host.SetActiveThreadAsync(existingEntry.Id).ConfigureAwait(true);
            await host.EmitShelfChangedAsync("thread-opened", existingEntry.Id).ConfigureAwait(true);
            return ChatWorkspaceDomain.ToSummary(host.OwnBrain, existingEntry);
        }

        var title = string.IsNullOrWhiteSpace(friend.Name) ? friend.Account.Value : friend.Name;
        var roomId = await dir.CreateShared(title, ThreadKind.DirectPerson).ConfigureAwait(true);
        var conv = host.Conversation(roomId);
        await conv.Configure(ThreadTrustPosture.CrossBrainShared, ThreadKind.DirectPerson, title).ConfigureAwait(true);
        await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
        await host.Friends().LinkDirectThread(friend.Account, ThreadRef.From(roomId).ToWire());

        var entryId = Threads.EntryIdFor(host.OwnBrain, roomId);
        var opened = await dir.Open(entryId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(opened.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("dm-created", opened.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, opened);
    }

    public static async Task<ChatThreadSummaryDto> CreateRoomAsync(
        ChatWorkspaceCommandHost host,
        string title,
        AccountId[] friendAccounts,
        bool includeAssistant,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanTitle = Threads.ValidTitle(title);
        var dir = host.Threads();
        var roomId = await dir.CreateShared(cleanTitle, ThreadKind.SharedRoom, includeIno: includeAssistant).ConfigureAwait(true);
        var conv = host.Conversation(roomId);
        await conv.Configure(
            ThreadTrustPosture.CrossBrainShared,
            ThreadKind.SharedRoom,
            cleanTitle,
            includeAssistant ? InoAssistantDefinition.DefaultAgentId : null).ConfigureAwait(true);

        if (friendAccounts is { Length: > 0 })
        {
            var friends = await host.Friends().List().ConfigureAwait(true);
            foreach (var account in friendAccounts.Distinct())
            {
                var friend = friends.FirstOrDefault(f =>
                    string.Equals(f.Account.Value, account.Value, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(f.Brain.Value, account.Value, StringComparison.OrdinalIgnoreCase))
                    ?? throw new KeyNotFoundException($"Friend '{account.Value}' was not found.");
                await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
            }
        }

        if (includeAssistant)
        {
            var settings = await ReadSettingsOptionalAsync(host).ConfigureAwait(true);
            var confined = SharedRoomAgentPolicy.Confine(InoAssistantDefinition.For(settings));
            await conv.Seat(InoAssistantDefinition.DefaultAgentId, confined).ConfigureAwait(true);
        }

        var entryId = Threads.EntryIdFor(host.OwnBrain, roomId);
        var opened = await dir.Open(entryId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(opened.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("room-created", opened.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, opened);
    }

    public static async Task<ChatThreadSummaryDto> AddMembersAsync(
        ChatWorkspaceCommandHost host,
        string threadId,
        AccountId[] accounts,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(accounts);
        var entry = await host.Threads().Get(threadId).ConfigureAwait(true)
            ?? throw new KeyNotFoundException($"No thread '{threadId}' is indexed.");
        if (entry.Kind != ThreadKind.SharedRoom)
        {
            throw new InvalidOperationException("Only a room takes more members; a direct message is between two people.");
        }

        var friends = await host.Friends().List().ConfigureAwait(true);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        foreach (var account in accounts.Distinct())
        {
            var friend = friends.FirstOrDefault(f =>
                string.Equals(f.Account.Value, account.Value, StringComparison.OrdinalIgnoreCase))
                ?? throw new KeyNotFoundException($"Friend '{account.Value}' was not found.");
            await conv.Invite(friend.Account, friend.Brain).ConfigureAwait(true);
        }

        await host.EmitShelfChangedAsync("members-added", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> RemoveMemberAsync(
        ChatWorkspaceCommandHost host,
        string threadId,
        AccountId account,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(account.Value);
        var entry = await host.Threads().Get(threadId).ConfigureAwait(true)
            ?? throw new KeyNotFoundException($"No thread '{threadId}' is indexed.");
        if (entry.Kind != ThreadKind.SharedRoom)
        {
            throw new InvalidOperationException("Only a room removes members; a direct message is ended by either person.");
        }

        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        await conv.RemoveMember(account).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("member-removed", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task<ChatThreadSummaryDto> OpenThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await host.Threads().Open(cleanId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(entry.Id).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-opened", entry.Id).ConfigureAwait(true);
        return ChatWorkspaceDomain.ToSummary(host.OwnBrain, entry);
    }

    public static async Task RenameThreadAsync(ChatWorkspaceCommandHost host, string threadId, string title, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var valid = Threads.ValidTitle(title);
        await host.Threads().Rename(cleanId, valid).ConfigureAwait(true);
        try
        {
            var conv = await ResolveConversationAsync(host, cleanId).ConfigureAwait(true);
            await conv.Rename(valid, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Optional conversation rename sync skipped for '{ThreadId}'.", cleanId);
        }

        await host.EmitShelfChangedAsync("thread-renamed", cleanId).ConfigureAwait(true);
    }

    public static async Task ArchiveThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        if (ChatWorkspaceDomain.IsMain(cleanId))
        {
            throw new InvalidOperationException("The pinned 'main' thread cannot be archived.");
        }

        await host.Threads().Archive(cleanId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-archived", cleanId).ConfigureAwait(true);
    }

    public static async Task RestoreThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        await host.Threads().Unarchive(cleanId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-restored", cleanId).ConfigureAwait(true);
    }

    public static async Task<int> ClearTodaySessionsAsync(ChatWorkspaceCommandHost host, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var dir = host.Threads();
        var page = await dir.List(archived: false, skip: 0, take: Threads.MaxPage).ConfigureAwait(true);
        var cleared = 0;
        foreach (var entry in page.Entries)
        {
            if (!ChatWorkspaceDomain.ShouldClearToday(entry))
            {
                continue;
            }

            await dir.Archive(entry.Id).ConfigureAwait(true);
            cleared++;
        }

        if (cleared > 0)
        {
            await host.SetActiveThreadAsync(ChatWorkspaceDomain.MainThreadId).ConfigureAwait(true);
            await host.EmitShelfChangedAsync("today-cleared", null).ConfigureAwait(true);
        }

        return cleared;
    }

    public static async Task SetFavouriteAsync(ChatWorkspaceCommandHost host, string threadId, bool favourite, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var dir = host.Threads();
        _ = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        await dir.SetFavourite(cleanId, favourite).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-favourite", cleanId).ConfigureAwait(true);
    }

    public static async Task SetPinnedAsync(ChatWorkspaceCommandHost host, string threadId, bool pinned, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        var dir = host.Threads();
        _ = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        await dir.SetPinned(cleanId, pinned).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-pinned", cleanId).ConfigureAwait(true);
    }

    public static async Task SetFolderAsync(ChatWorkspaceCommandHost host, string threadId, string? folder, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await host.Threads().SetFolder(threadId.Trim(), folder).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-folder", threadId.Trim()).ConfigureAwait(true);
    }

    public static async Task MarkReadAsync(ChatWorkspaceCommandHost host, string threadId, long revision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await host.Threads().MarkRead(threadId.Trim(), revision).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-read", threadId.Trim()).ConfigureAwait(true);
    }

    public static async Task LeaveThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        if (ChatWorkspaceDomain.IsMain(cleanId))
        {
            throw new InvalidOperationException("Cannot leave the primary 'main' thread.");
        }

        var entry = await host.Threads().Get(cleanId).ConfigureAwait(true);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry);
        try
        {
            await host.Conversation(convId).Leave().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Best-effort conversation Leave skipped for '{ThreadId}'.", cleanId);
        }

        await host.Threads().Leave(convId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(ChatWorkspaceDomain.MainThreadId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-left", cleanId).ConfigureAwait(true);
    }

    public static async Task SelectModelAsync(
        ChatWorkspaceCommandHost host,
        string threadId,
        ModelId model,
        bool makeDefault,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var dir = host.Threads();
        var entry = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        await dir.SetModel(entry.Id, model.Value.Trim()).ConfigureAwait(true);

        if (makeDefault && host.UserSettings() is { } settingsNeuron)
        {
            await settingsNeuron.SetRole(ModelRole.Chat, new ModelId(model.Value.Trim())).ConfigureAwait(true);
        }

        if (entry.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, entry.Id, entry);
            var conv = host.Conversation(convId);
            await EnsureAssistantSeatedAsync(host, conv, new ModelId(model.Value.Trim()), forceReseat: true).ConfigureAwait(true);
        }

        await host.EmitShelfChangedAsync("model-selected", entry.Id).ConfigureAwait(true);
    }

    public static async Task SetTypingAsync(ChatWorkspaceCommandHost host, string threadId, bool isTyping, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        host.RecordTyping(cleanId, host.OwnerAccount, isTyping);
        try
        {
            var conv = await ResolveConversationAsync(host, cleanId).ConfigureAwait(true);
            await conv.SetTyping(isTyping, ct).ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Optional conversation SetTyping skipped for '{ThreadId}'.", cleanId);
        }
    }

    public static async Task HeartbeatPresenceAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        try
        {
            var conv = await ResolveConversationAsync(host, cleanId).ConfigureAwait(true);
            await conv.Here().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Optional conversation Here heartbeat skipped for '{ThreadId}'.", cleanId);
        }
    }

    private static async Task<IConversation> ResolveConversationAsync(ChatWorkspaceCommandHost host, string threadId)
    {
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await host.Threads().Get(cleanId).ConfigureAwait(true);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry);
        return host.Conversation(convId);
    }

    private static async Task EnsureAssistantSeatedAsync(
        ChatWorkspaceCommandHost host,
        IConversation conversation,
        ModelId? explicitModel,
        bool forceReseat = false)
    {
        AgentDefinition? existing = null;
        if (!forceReseat)
        {
            try
            {
                existing = await conversation.ReadSeatedAgent(InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                host.Logger.LogDebug(error, "Optional seated agent check skipped.");
            }
        }

        var settings = await ReadSettingsOptionalAsync(host).ConfigureAwait(true);
        var def = InoAssistantDefinition.For(settings, explicitModel);

        if (!forceReseat && existing is not null && explicitModel is null)
        {
            if (string.Equals(existing.Instructions, def.Instructions, StringComparison.Ordinal))
            {
                return;
            }

            // Auto-refresh stale persisted persona instructions while preserving the seated model selection.
            def = def with { Model = existing.Model ?? def.Model };
        }

        await conversation.Seat(InoAssistantDefinition.DefaultAgentId, def).ConfigureAwait(true);
    }

    private static async Task<UserSettingsState?> ReadSettingsOptionalAsync(ChatWorkspaceCommandHost host)
    {
        if (host.UserSettings() is not { } settingsNeuron)
        {
            return null;
        }

        try
        {
            return await settingsNeuron.Read().ConfigureAwait(true);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            host.Logger.LogDebug(error, "Optional IUserSettings.Read skipped during chat command.");
            return null;
        }
    }
}
