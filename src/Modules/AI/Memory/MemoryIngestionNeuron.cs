using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Native in-process DDD reactor (<c>ai.memory.ingestion</c>) that imports Calendar and Plaud <c>.sqlite</c> attachments
/// one bounded page per turn via <see cref="ISqliteImporters.ImportPage"/> and keep-alive turn timers.
/// Guarantees every Orleans grain turn finishes in ~2-5s (well under the 30s grain call timeout), emits zero outbox
/// page-chaining signals, and persists <see cref="PendingSqliteImport"/> jobs so interrupted imports auto-resume
/// from <c>WorkItemGrain</c>'s durable WAL cursor.
/// </summary>
internal interface IMemoryIngestionPump
{
    Task PumpNextPageAsync(CancellationToken ct = default);
}

[Neuron(NeuronType, State = "memory-ingestion")]
[Reacts(typeof(IConversation), typeof(UserMessagePosted))]
[Reacts(typeof(IPersonalMemory), typeof(AttachmentStored))]
[Reacts(typeof(IAttachments), typeof(AttachmentStored))]
internal sealed partial class MemoryIngestionNeuron(
    EdgeAuthority? edgeAuthority = null,
    ILogger<MemoryIngestionNeuron>? logger = null) : Neuron<MemoryIngestionState>, IMemoryIngestionPump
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
        if (State.ActiveImports.Length > 0)
        {
            ScheduleNextPumpTurn();
        }
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (!string.Equals(name, PumpTimerName, StringComparison.Ordinal))
        {
            return;
        }

        await PumpNextActivePageAsync(cancellationToken).ConfigureAwait(true);
    }

    [On]
    public async Task On(UserMessagePosted posted)
    {
        ArgumentNullException.ThrowIfNull(posted);
        if (posted.TrustPosture == ThreadTrustPosture.CrossBrainShared
            || posted.Attachments is not { Length: > 0 })
        {
            return;
        }

        var conversationKey = IConversation.KeyOf(posted.Id);
        foreach (var attachment in posted.Attachments)
        {
            if (!AttachmentValidator.IsSqliteMediaType(attachment.MediaType))
            {
                continue;
            }

            await BeginIngestionAsync(attachment.Id, attachment.FileName, conversationKey, allowRetry: false).ConfigureAwait(true);
        }
    }

    [On]
    public Task On(AttachmentStored stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        if (!AttachmentValidator.IsSqliteMediaType(stored.MediaType))
        {
            return Task.CompletedTask;
        }

        var conversationKey = string.IsNullOrWhiteSpace(stored.ConversationKey) ? "conversations/main" : stored.ConversationKey;
        return BeginIngestionAsync(stored.AttachmentId, stored.FileName, conversationKey, allowRetry: true);
    }

    private async Task BeginIngestionAsync(string attachmentId, string fileName, string conversationKey, bool allowRetry)
    {
        if (string.IsNullOrWhiteSpace(attachmentId))
        {
            return;
        }

        var cleanId = attachmentId.Trim();
        if (!allowRetry && State.ProcessedAttachmentIds.Contains(cleanId, StringComparer.Ordinal))
        {
            return;
        }

        var nextProcessed = State.ProcessedAttachmentIds
            .Where(id => !string.Equals(id, cleanId, StringComparison.Ordinal))
            .Append(cleanId)
            .TakeLast(MaxProcessedHistory)
            .ToArray();

        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var importers = Brain.Get<ISqliteImporters>();
            var chat = Brain.Get<IConversation>(conversationKey);
            var match = await importers.Recognize(cleanId).ConfigureAwait(true);
            await chat.PostReply("ino", match.Explain(fileName)).ConfigureAwait(true);
            if (!match.Matched)
            {
                await Store(State with
                {
                    Revision = State.Revision + 1,
                    ProcessedAttachmentIds = nextProcessed,
                }).ConfigureAwait(true);
                return;
            }

            // If retrying a previously cancelled/failed import, clear its terminal work snapshot by starting fresh when needed.
            if (allowRetry)
            {
                var work = Brain.Get<IWork>();
                var workId = WorkId.From(OwnerId, cleanId);
                var existing = await work.Inspect(workId).ConfigureAwait(true);
                if (existing?.TypedPhase is WorkPhaseState.CancelledPhase or WorkPhaseState.FailedPhase)
                {
                    await work.Begin(OwnerId, cleanId, fileName, match.Total, conversationKey).ConfigureAwait(true);
                }
            }

            var pending = new PendingSqliteImport(cleanId, fileName, match.ImporterId!, conversationKey, OwnerId);
            var nextActive = State.ActiveImports
                .Where(item => !string.Equals(item.AttachmentId, cleanId, StringComparison.Ordinal))
                .Append(pending)
                .ToArray();

            await Store(State with
            {
                Revision = State.Revision + 1,
                ProcessedAttachmentIds = nextProcessed,
                ActiveImports = nextActive,
            }).ConfigureAwait(true);

            ScheduleNextPumpTurn();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogStartImportFailed(_logger, ex, cleanId, fileName);
            await RemoveActiveImportAsync(cleanId).ConfigureAwait(true);
        }
    }

    public Task PumpNextPageAsync(CancellationToken ct = default)
    {
        RequireSameBrain();
        return PumpNextActivePageAsync(ct);
    }

    private void ScheduleNextPumpTurn()
    {
        if (State.ActiveImports.Length == 0)
        {
            Context.Timers.Stop(PumpTimerName);
            return;
        }

        if (IsVirtualTestClock)
        {
            // TestOS uses a manual TestClock that does not tick wall-clock timers unless advanced;
            // Defer dispatches a real non-interleaved turn via proxy so concurrent reaction turns stay serialized
            // and chained Defer turns flush deterministically through TestNeuronHost.Turn.
            Defer(() => Get<IMemoryIngestionPump>(Id).PumpNextPageAsync(CancellationToken.None));
            return;
        }

        // On an Orleans silo, a one-shot keep-alive grain timer schedules each page as its own independent
        // grain turn (interleaved cleanly with incoming Cancel/Inspect turns and zero outbox signal churn).
        Context.Timers.Start(PumpTimerName, due: TimeSpan.FromMilliseconds(15), period: null, keepAlive: true);
    }

    private async Task PumpNextActivePageAsync(CancellationToken ct)
    {
        if (State.ActiveImports.Length == 0)
        {
            Context.Timers.Stop(PumpTimerName);
            return;
        }

        var pending = State.ActiveImports[0];
        try
        {
            using var moduleScope = edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));
            var work = Brain.Get<IWork>();
            var workId = WorkId.From(pending.OwnerScriptId, pending.AttachmentId);
            var currentWork = await work.Inspect(workId, ct).ConfigureAwait(true);
            if (currentWork is { IsCancelled: true })
            {
                await Brain.Get<IConversation>(pending.ConversationKey)
                    .PostReply("ino", $"Import of **{pending.FileName}** cancelled.", ct: ct)
                    .ConfigureAwait(true);
                await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
            }
            else
            {
                var step = await Brain.Get<ISqliteImporters>()
                    .ImportPage(pending.AttachmentId, pending.FileName, pending.ImporterId, pending.ConversationKey, pending.OwnerScriptId, ct)
                    .ConfigureAwait(true);

                if (!step.HasMore || step.Cancelled)
                {
                    await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogImportPageFailed(_logger, ex, pending.AttachmentId, pending.FileName);
            await RemoveActiveImportAsync(pending.AttachmentId).ConfigureAwait(true);
        }

        if (State.ActiveImports.Length > 0)
        {
            ScheduleNextPumpTurn();
        }
        else
        {
            Context.Timers.Stop(PumpTimerName);
        }
    }

    private async Task RemoveActiveImportAsync(string attachmentId)
    {
        if (!State.ActiveImports.Any(item => string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal)))
        {
            return;
        }

        var remaining = State.ActiveImports
            .Where(item => !string.Equals(item.AttachmentId, attachmentId, StringComparison.Ordinal))
            .ToArray();
        await Store(State with
        {
            Revision = State.Revision + 1,
            ActiveImports = remaining,
        }).ConfigureAwait(true);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "MemoryIngestionNeuron failed starting SQLite import '{AttachmentId}' ({FileName}).")]
    private static partial void LogStartImportFailed(ILogger logger, Exception error, string attachmentId, string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "MemoryIngestionNeuron failed importing page for SQLite attachment '{AttachmentId}' ({FileName}).")]
    private static partial void LogImportPageFailed(ILogger logger, Exception error, string attachmentId, string fileName);
}

public sealed record PendingSqliteImport(
    string AttachmentId,
    string FileName,
    string ImporterId,
    string ConversationKey,
    string OwnerScriptId);

public sealed record MemoryIngestionState
{
    public long Revision { get; init; }
    public string[] ProcessedAttachmentIds { get; init; } = [];
    public PendingSqliteImport[] ActiveImports { get; init; } = [];
}
