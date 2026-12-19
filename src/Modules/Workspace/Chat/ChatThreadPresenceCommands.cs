using DigitalBrain;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

internal static partial class ChatWorkspaceCommandService
{
    public static async Task MarkReadAsync(ChatWorkspaceCommandHost host, string threadId, long revision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        await host.Threads().MarkRead(cleanId, revision).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-read", cleanId).ConfigureAwait(true);
    }

    public static async Task LeaveThreadAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = threadId.Trim();
        if (ChatWorkspaceDomain.IsMain(cleanId)) { throw new InvalidOperationException("Cannot leave the primary 'main' thread."); }

        var entry = await host.Threads().Get(cleanId).ConfigureAwait(true);
        var convId = ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, cleanId, entry);
        try { await host.Conversation(convId).Leave().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogLeaveSkipped(host.Logger, error, cleanId); }

        await host.Threads().Leave(convId).ConfigureAwait(true);
        await host.SetActiveThreadAsync(ChatWorkspaceDomain.MainThreadId).ConfigureAwait(true);
        await host.EmitShelfChangedAsync("thread-left", cleanId).ConfigureAwait(true);
    }

    public static async Task SelectModelAsync(ChatWorkspaceCommandHost host, string threadId, ModelId model, bool makeDefault, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(model.Value);
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        var dir = host.Threads();
        var entry = await dir.Get(cleanId).ConfigureAwait(true) ?? await dir.Open(cleanId).ConfigureAwait(true);
        var cleanModel = model.Value.Trim();
        await dir.SetModel(entry.Id, cleanModel).ConfigureAwait(true);

        if (makeDefault && host.UserSettings() is { } settingsNeuron) { await settingsNeuron.SetRole(ModelRole.Chat, new ModelId(cleanModel)).ConfigureAwait(true); }
        if (entry.TrustPosture == ThreadTrustPosture.OwnerTrusted)
        {
            var conv = host.Conversation(ChatWorkspaceDomain.ResolveConversationNeuronId(host.OwnBrain, entry.Id, entry));
            await EnsureAssistantSeatedAsync(host, conv, new ModelId(cleanModel), forceReseat: true).ConfigureAwait(true);
        }
        await host.EmitShelfChangedAsync("model-selected", entry.Id).ConfigureAwait(true);
    }

    public static async Task SetTypingAsync(ChatWorkspaceCommandHost host, string threadId, bool isTyping, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        host.RecordTyping(cleanId, host.OwnerAccount, isTyping);
        try { await (await ResolveConversationAsync(host, cleanId).ConfigureAwait(true)).SetTyping(isTyping, ct).ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogTypingSkipped(host.Logger, error, cleanId); }
    }

    public static async Task HeartbeatPresenceAsync(ChatWorkspaceCommandHost host, string threadId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cleanId = string.IsNullOrWhiteSpace(threadId) ? ChatWorkspaceDomain.MainThreadId : threadId.Trim();
        try { await (await ResolveConversationAsync(host, cleanId).ConfigureAwait(true)).Here().ConfigureAwait(true); }
        catch (Exception error) when (error is not OperationCanceledException) { LogHeartbeatSkipped(host.Logger, error, cleanId); }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Best-effort conversation Leave skipped for '{ThreadId}'.")]
    private static partial void LogLeaveSkipped(ILogger logger, Exception error, string threadId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional conversation SetTyping skipped for '{ThreadId}'.")]
    private static partial void LogTypingSkipped(ILogger logger, Exception error, string threadId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Optional conversation Here heartbeat skipped for '{ThreadId}'.")]
    private static partial void LogHeartbeatSkipped(ILogger logger, Exception error, string threadId);
}
