using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal sealed class CheckpointingCompactionStrategy(
    SummarizationCompactionStrategy inner,
    Func<string, CancellationToken, Task> onSummaryPersisted) : CompactionStrategy(CompactionTriggers.Always)
{
    private string? _lastPersistedSummary;

    protected override async ValueTask<bool> CompactCoreAsync(CompactionMessageIndex index, ILogger logger, CancellationToken ct)
    {
        var compacted = await inner.CompactAsync(index, logger, ct).ConfigureAwait(false);
        if (!compacted)
        {
            return false;
        }

        var summaryText = ExtractSummaryText(index);
        if (!string.IsNullOrWhiteSpace(summaryText)
            && !string.Equals(summaryText, _lastPersistedSummary, StringComparison.Ordinal))
        {
            _lastPersistedSummary = summaryText;
            await onSummaryPersisted(summaryText, ct).ConfigureAwait(false);
        }

        return true;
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
