using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class CheckpointingCompactionStrategy(
    SummarizationCompactionStrategy inner,
    Func<string, EntryId?, CancellationToken, Task> onSummaryPersisted) : CompactionStrategy(CompactionTriggers.Always)
{
    private string? _lastPersistedSummary;
    private EntryId? _lastPersistedUpTo;

    public CheckpointingCompactionStrategy(
        SummarizationCompactionStrategy inner,
        Func<string, CancellationToken, Task> onSummaryPersisted)
        : this(inner, (summary, _, ct) => onSummaryPersisted(summary, ct))
    {
    }

    protected override async ValueTask<bool> CompactCoreAsync(CompactionMessageIndex index, ILogger logger, CancellationToken ct)
    {
        var compacted = await inner.CompactAsync(index, logger, ct).ConfigureAwait(false);
        if (!compacted)
        {
            return false;
        }

        var summaryText = ExtractSummaryText(index);
        var lastExcludedUpTo = ExtractLastExcludedEntryId(index);
        if (!string.IsNullOrWhiteSpace(summaryText)
            && (!string.Equals(summaryText, _lastPersistedSummary, StringComparison.Ordinal)
                || lastExcludedUpTo != _lastPersistedUpTo))
        {
            _lastPersistedSummary = summaryText;
            _lastPersistedUpTo = lastExcludedUpTo;
            await onSummaryPersisted(summaryText, lastExcludedUpTo, ct).ConfigureAwait(false);
        }

        return true;
    }

    internal static EntryId? ExtractLastExcludedEntryId(CompactionMessageIndex index)
    {
        EntryId? lastExcluded = null;
        foreach (var group in index.Groups)
        {
            if (!group.IsExcluded || group.Kind == CompactionGroupKind.Summary)
            {
                continue;
            }

            foreach (var message in group.Messages)
            {
                if (ConversationGrainHistoryProvider.TryGetEntryId(message) is { } entryId)
                {
                    lastExcluded = entryId;
                }
            }
        }

        return lastExcluded;
    }

    private static string? ExtractSummaryText(CompactionMessageIndex index)
    {
        foreach (var group in index.Groups)
        {
            if (group is { IsExcluded: false, Kind: CompactionGroupKind.Summary })
            {
                var joined = string.Join(
                    "\n",
                    group.Messages.Select(static m => m.Text).Where(static t => !string.IsNullOrWhiteSpace(t))).Trim();
                if (joined.Length > 0)
                {
                    return joined;
                }
            }
        }

        return index.GetIncludedMessages()
            .FirstOrDefault(static m => m.Role == ChatRole.System && !string.IsNullOrWhiteSpace(m.Text))
            ?.Text?.Trim();
    }
}
