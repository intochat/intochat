using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Flutter.Conversations;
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

internal static partial class ChatWorkspaceCommandService
{
    public static async Task<ChatSendResultDto> SendMessageAsync(
        ChatWorkspaceCommandHost host, string threadId, string text, ModelId? model,
        AttachmentRef[]? attachments, string? clientMessageId, string? replyToEntryId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var dir = host.Threads();
        var entry = await dir.Get(cleanId).ConfigureAwait(true);
        if (entry is null && !NeuronId.TryParse(cleanId, out _)) { entry = await dir.Open(cleanId).ConfigureAwait(true); }

        var conv = host.Conversation(ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry));
        if (entry is null || entry.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            await EnsureAssistantSeatedAsync(host, conv, model).ConfigureAwait(true);
        }

        EntryId? replyTo = string.IsNullOrWhiteSpace(replyToEntryId) ? null : new EntryId(replyToEntryId.Trim());
        var runId = await conv.Say(text, model, attachments, clientMessageId, replyTo).ConfigureAwait(true);
        var view = await conv.Read().ConfigureAwait(true);
        if ((entry is null || entry.IsHost) && model is { Value.Length: > 0 } m) { await dir.SetModel(cleanId, m.Value).ConfigureAwait(true); }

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
        if (!remove) { await DispatchReactionCognitiveFeedbackAsync(host, conv, threadId, cleanEntryId, cleanEmoji, ct).ConfigureAwait(true); }
        await host.EmitShelfChangedAsync("message-reacted", threadId).ConfigureAwait(true);
    }

    public static async Task StopRunAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        await (await ResolveConversationAsync(host, threadId).ConfigureAwait(true)).Stop().ConfigureAwait(true);
    }

    public static async Task<string> RegenerateReplyAsync(ChatWorkspaceCommandHost host, string threadId, string replyEntryId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(replyEntryId);
        var conv = await ResolveConversationAsync(host, threadId).ConfigureAwait(true);
        return await conv.Regenerate(new EntryId(replyEntryId.Trim())).ConfigureAwait(true);
    }

    private static async Task DispatchReactionCognitiveFeedbackAsync(
        ChatWorkspaceCommandHost host, IConversation conv, string threadId, EntryId targetId, string emoji, CancellationToken ct)
    {
        var isPositive = emoji is "👍" or "👍🏻" or "👍🏼" or "👍🏽" or "👍🏾" or "👍🏿" or "+1";
        var isNegative = emoji is "❌" or "👎" or "👎🏻" or "👎🏼" or "👎🏽" or "👎🏾" or "👎🏿" or "-1";
        var isMemoryPin = emoji is "🧠";
        if (!isPositive && !isNegative && !isMemoryPin) { return; }

        var targetSaid = await TryReadSaidEntryAsync(host, conv, targetId).ConfigureAwait(true);
        if (targetSaid is null) { return; }

        var cleanThread = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        if ((isPositive || isNegative) && targetSaid.By is Participant.Assistant)
        {
            await RecordAssistantFeedbackAsync(host, conv, cleanThread, targetId, targetSaid, emoji, isPositive, isNegative, ct).ConfigureAwait(true);
        }
        if (isMemoryPin && !string.IsNullOrWhiteSpace(targetSaid.Text) && host.BrainMemory?.Invoke() is { } memory)
        {
            await TryPinMemoryAsync(host, memory, cleanThread, targetId, targetSaid.Text.Trim(), ct).ConfigureAwait(true);
        }
    }

    private static async Task<Said?> TryReadSaidEntryAsync(ChatWorkspaceCommandHost host, IConversation conv, EntryId targetId)
    {
        try { return (await conv.Read().ConfigureAwait(true)).Entries.OfType<Said>().FirstOrDefault(s => s.Id == targetId && !s.Deleted); }
        catch (Exception error) when (error is not OperationCanceledException) { LogReactionReadSkipped(host.Logger, error, targetId.Value); return null; }
    }

    private static async Task RecordAssistantFeedbackAsync(
        ChatWorkspaceCommandHost host, IConversation conv, string cleanThread, EntryId targetId,
        Said targetSaid, string emoji, bool isPositive, bool isNegative, CancellationToken ct)
    {
        var turnId = targetSaid.GiReceipt?.TurnId is { Length: > 0 } t ? t : (EntryIds.RunOf(targetId) ?? targetId.Value);
        var baseReceipt = targetSaid.GiReceipt ?? new GiTurnReceipt { TurnId = turnId, TimestampUtc = host.UtcNow(), Confidence = isPositive ? 1.0 : 0.1 };
        try { await conv.AttachGiReceipt(turnId, baseReceipt with { OutcomeStatus = isPositive ? "ConfirmedPositive" : "InhibitedNegative" }, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogAttachReceiptSkipped(host.Logger, error, targetId.Value); }

        if (host.ResonanceField?.Invoke() is not { } resonance) { return; }
        await TryObserveResonanceAsync(host, resonance, baseReceipt, cleanThread, turnId, targetId, targetSaid.Text, emoji, isPositive ? 1.0f : -1.0f, isNegative, ct).ConfigureAwait(true);
    }

    private static async Task TryObserveResonanceAsync(
        ChatWorkspaceCommandHost host, IResonanceField resonance, GiTurnReceipt baseReceipt, string cleanThread,
        string turnId, EntryId targetId, string text, string emoji, float score, bool isNegative, CancellationToken ct)
    {
        try
        {
            var tied = baseReceipt.WokenZettelIds is { Length: > 0 } z ? z : baseReceipt.ActiveSkillIds;
            var primaryKnot = $"turn:{cleanThread}:{turnId}";
            await resonance.Observe(new KnotObservation(primaryKnot, KnotModality.Text, null, $"conversations/{cleanThread}", tied ?? [], OutcomeScore: score, Summary: text.Length <= 240 ? text : text[..240]), ct).ConfigureAwait(true);
            if (isNegative && tied is { Length: > 0 })
            {
                await resonance.Inhibit(new KnotInhibition(primaryKnot, tied, -1.0f, $"User reacted {emoji} on entry {targetId.Value}."), ct).ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException) { LogResonanceSkipped(host.Logger, error); }
    }

    private static async Task TryPinMemoryAsync(ChatWorkspaceCommandHost host, IBrainMemory memory, string cleanThread, EntryId targetId, string text, CancellationToken ct)
    {
        try { await memory.RememberFactOrRule($"chat:{cleanThread}", text, "fact", "owner", 8, ct: ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogMemoryPinSkipped(host.Logger, error, targetId.Value); }
    }

    private static async Task<IConversation> ResolveConversationAsync(ChatWorkspaceCommandHost host, string threadId)
    {
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var entry = await host.Threads().Get(cleanId).ConfigureAwait(true);
        return host.Conversation(ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry));
    }

    private static async Task EnsureAssistantSeatedAsync(
        ChatWorkspaceCommandHost host, IConversation conversation, ModelId? explicitModel, bool forceReseat = false)
    {
        AgentDefinition? existing = null;
        if (!forceReseat)
        {
            try { existing = await conversation.ReadSeatedAgent(InoAssistantDefinition.DefaultAgentId).ConfigureAwait(true); }
            catch (Exception error) when (error is not OperationCanceledException) { LogSeatedAgentSkipped(host.Logger, error); }
        }

        var settings = await ReadSettingsOptionalAsync(host).ConfigureAwait(true);
        var def = InoAssistantDefinition.For(settings, explicitModel);
        if (!forceReseat && existing is not null && explicitModel is null)
        {
            if (string.Equals(existing.Instructions, def.Instructions, StringComparison.Ordinal)) { return; }
            def = def with { Model = existing.Model ?? def.Model };
        }
        await conversation.Seat(InoAssistantDefinition.DefaultAgentId, def).ConfigureAwait(true);
    }

    private static async Task<UserSettingsState?> ReadSettingsOptionalAsync(ChatWorkspaceCommandHost host)
    {
        if (host.UserSettings() is not { } settingsNeuron) { return null; }
        try { return await settingsNeuron.Read().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogSettingsSkipped(host.Logger, error); return null; }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping cognitive reaction read for '{EntryId}'.")]
    private static partial void LogReactionReadSkipped(ILogger logger, Exception error, string entryId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional AttachGiReceipt reaction sync skipped for '{EntryId}'.")]
    private static partial void LogAttachReceiptSkipped(ILogger logger, Exception error, string entryId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IResonanceField reaction feedback skipped.")]
    private static partial void LogResonanceSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IBrainMemory pin skipped for '{EntryId}'.")]
    private static partial void LogMemoryPinSkipped(ILogger logger, Exception error, string entryId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional seated agent check skipped.")]
    private static partial void LogSeatedAgentSkipped(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional IUserSettings.Read skipped during chat command.")]
    private static partial void LogSettingsSkipped(ILogger logger, Exception error);
}
