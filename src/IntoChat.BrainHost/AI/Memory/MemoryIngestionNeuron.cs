using IntoChat.Access;
using IntoChat.Chat;
using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.Modules.AI.Memory;

internal interface IMemoryIngestionPump
{
    Task PumpNextPageAsync(CancellationToken ct = default);
}

[Neuron(NeuronType, State = "memory-ingestion")]
[Reacts(typeof(ConversationNeuron), typeof(UserMessagePosted))]
[Reacts(typeof(IPersonalMemory), typeof(AttachmentStored))]
[Reacts(typeof(IAttachments), typeof(AttachmentStored))]
internal sealed partial class MemoryIngestionNeuron(
    CallerAuthority? edgeAuthority = null,
    ILogger<MemoryIngestionNeuron>? logger = null,
    IServiceProvider? services = null) : Neuron<MemoryIngestionState>, IMemoryIngestionPump
{
    internal const string NeuronType = "ai.memory.ingestion";
    internal const string OwnerId = "ino/ino-memory-import";
    private const string PumpTimerName = "pump";
    private const int MaxProcessedHistory = 256;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<MemoryIngestionNeuron>.Instance;
    private bool IsVirtualTestClock => Context.Time.GetType().Name is "TestClock" or "ManualTime";

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken).ConfigureAwait(true);
        if (State.ActiveImports.Length > 0) { ScheduleNextPumpTurn(); }
    }

    protected override Task OnReminder(string name, CancellationToken cancellationToken)
        => string.Equals(name, PumpTimerName, StringComparison.Ordinal)
            ? PumpNextActivePageAsync(cancellationToken)
            : Task.CompletedTask;

    [On]
    public async Task On(UserMessagePosted posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (posted.TrustPosture == ThreadTrustPosture.CrossBrainShared || posted.Attachments is not { Length: > 0 }) { return; }

        var conversationKey = ChatDefaults.KeyOf(posted.Id);
        foreach (var attachment in posted.Attachments)
        {
            if (AttachmentValidator.IsSqliteMediaType(attachment.MediaType))
            {
                await BeginIngestionAsync(attachment.Id, attachment.FileName, conversationKey, allowRetry: false).ConfigureAwait(true);
            }
        }
    }

    [On]
    public Task On(AttachmentStored stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!AttachmentValidator.IsSqliteMediaType(stored.MediaType)) { return Task.CompletedTask; }
        var conversationKey = string.IsNullOrWhiteSpace(stored.ConversationKey) ? "conversations/main" : stored.ConversationKey;
        return BeginIngestionAsync(stored.AttachmentId, stored.FileName, conversationKey, allowRetry: true);
    }

    public Task PumpNextPageAsync(CancellationToken ct = default)
    {
        RequireSameBrain();
        return PumpNextActivePageAsync(ct);
    }

    private async Task BeginIngestionAsync(string attachmentId, string fileName, string conversationKey, bool allowRetry)
    {
        if (string.IsNullOrWhiteSpace(attachmentId)) { return; }
        var cleanId = attachmentId.Trim();
        if (!allowRetry && State.ProcessedAttachmentIds.Contains(cleanId, StringComparer.Ordinal)) { return; }

        var nextProcessed = State.ProcessedAttachmentIds.Where(id => !string.Equals(id, cleanId, StringComparison.Ordinal)).Append(cleanId).TakeLast(MaxProcessedHistory).ToArray();
        try
        {
            await StartRecognizedImportAsync(cleanId, fileName, conversationKey, allowRetry, nextProcessed).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogStartImportFailed(_logger, ex, cleanId, fileName);
            await RemoveActiveImportAsync(cleanId).ConfigureAwait(true);
        }
    }

    private async Task StartRecognizedImportAsync(string cleanId, string fileName, string conversationKey, bool allowRetry, string[] nextProcessed)
    {
        using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
        var match = await Brain.Get<ISqliteImporters>().Recognize(cleanId).ConfigureAwait(true);
        await PostChatReplyAsync(conversationKey, match.Explain(fileName), CancellationToken.None).ConfigureAwait(true);
        if (!match.Matched)
        {
            await Store(State with { Revision = State.Revision + 1, ProcessedAttachmentIds = nextProcessed }).ConfigureAwait(true);
            return;
        }

        if (allowRetry) { await ResetTerminalRetryAsync(cleanId, fileName, match.Total, conversationKey).ConfigureAwait(true); }
        var pending = new PendingSqliteImport(cleanId, fileName, match.ImporterId!, conversationKey, OwnerId);
        var nextActive = State.ActiveImports.Where(item => !string.Equals(item.AttachmentId, cleanId, StringComparison.Ordinal)).Append(pending).ToArray();
        await Store(State with { Revision = State.Revision + 1, ProcessedAttachmentIds = nextProcessed, ActiveImports = nextActive }).ConfigureAwait(true);
        ScheduleNextPumpTurn();
    }

    private async Task ResetTerminalRetryAsync(string cleanId, string fileName, int total, string conversationKey)
    {
        var orchestrator = Brain.Get<IOrchestrator>();
        var existing = await orchestrator.Inspect(OrchestrationId.From(OwnerId, cleanId)).ConfigureAwait(true);
        if (existing?.Phase is TaskPhase.Cancelled or TaskPhase.Failed)
        {
            await orchestrator.Start(OwnerId, cleanId, fileName, conversationKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, fileName, TotalSteps: Math.Max(1, total))]).ConfigureAwait(true);
        }
    }

    private void ScheduleNextPumpTurn()
    {
        if (State.ActiveImports.Length == 0) { Context.Timers.Stop(PumpTimerName); return; }
        if (IsVirtualTestClock)
        {
            Defer(() => Get<IMemoryIngestionPump>(Id).PumpNextPageAsync(CancellationToken.None));
            return;
        }
        Context.Timers.Start(PumpTimerName, due: TimeSpan.FromMilliseconds(15), period: null, keepAlive: true);
    }

    private async Task PumpNextActivePageAsync(CancellationToken ct)
    {
        if (State.ActiveImports.Length == 0) { Context.Timers.Stop(PumpTimerName); return; }

        var pending = State.ActiveImports[0];
        try
        {
            await ExecuteSingleImportStepAsync(pending, ct).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogImportPageFailed(_logger, ex, pending.AttachmentId, pending.FileName);
            await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
        }

        if (State.ActiveImports.Length > 0) { ScheduleNextPumpTurn(); } else { Context.Timers.Stop(PumpTimerName); }
    }

    private async Task ExecuteSingleImportStepAsync(PendingSqliteImport pending, CancellationToken ct)
    {
        using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
        var currentWork = await Brain.Get<IOrchestrator>().Inspect(OrchestrationId.From(pending.OwnerScriptId, pending.AttachmentId), ct).ConfigureAwait(true);
        if (currentWork is { IsCancelled: true })
        {
            await PostChatReplyAsync(pending.ConversationKey, $"Import of **{pending.FileName}** cancelled.", ct).ConfigureAwait(true);
            await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
            return;
        }

        var step = await Brain.Get<ISqliteImporters>().ImportPage(pending.AttachmentId, pending.FileName, pending.ImporterId, pending.ConversationKey, pending.OwnerScriptId, ct).ConfigureAwait(true);
        if (!step.HasMore || step.Cancelled) { await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true); }
    }

    private Task PostChatReplyAsync(string conversationKey, string text, CancellationToken ct)
        => ChatRuntimeDispatcher.DispatchAsync(
            services,
            ChatDefaults.ThreadId(Id.Brain, conversationKey),
            new PostChatAssistantReply(conversationKey, ChatDefaults.DefaultAgentId, text),
            ct);

    private async Task RemoveActiveImportAsync(string attachmentId)
    {
        if (!State.ActiveImports.Any(item => string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal))) { return; }
        var remaining = State.ActiveImports.Where(item => !string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal)).ToArray();
        await Store(State with { Revision = State.Revision + 1, ActiveImports = remaining }).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "MemoryIngestionNeuron failed starting SQLite import '{AttachmentId}' ({FileName}).")]
    private static partial void LogStartImportFailed(ILogger logger, Exception error, string attachmentId, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MemoryIngestionNeuron failed importing page for SQLite attachment '{AttachmentId}' ({FileName}).")]
    private static partial void LogImportPageFailed(ILogger logger, Exception error, string attachmentId, string fileName);
}

public sealed record PendingSqliteImport(string AttachmentId, string FileName, string ImporterId, string ConversationKey, string OwnerScriptId);

public sealed record MemoryIngestionState
{
    public long Revision { get; init; }
    public string[] ProcessedAttachmentIds { get; init; } = [];
    public PendingSqliteImport[] ActiveImports { get; init; } = [];
}
