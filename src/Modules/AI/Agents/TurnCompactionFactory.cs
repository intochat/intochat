using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Builds idiomatic <see cref="Microsoft.Agents.AI.Compaction"/> pipelines (<see cref="CompactionProvider"/> +
/// <see cref="PipelineCompactionStrategy"/>) for agent turns, evicting stale tool payloads first, summarizing
/// overflowing history onto durable per-conversation checkpoints, and bounding the final context window.
/// </summary>
internal static class TurnCompactionFactory
{
    public const int DefaultMaxContextWindowTokens = 128_000;
    public const int DefaultMaxOutputTokens = 8_192;
    public const int DefaultSummarizeThresholdTokens = 32_000;
    public const int DefaultSummarizeMessageThreshold = 36;

    public static CompactionStrategy CreateStrategy(
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null)
    {
        var stages = new List<CompactionStrategy>(3)
        {
            new ToolResultCompactionStrategy(
                CompactionTriggers.GroupsExceed(3),
                minimumPreservedGroups: 2),
        };

        if (summarizerClient is not null)
        {
            var tokenSummarizer = new SummarizationCompactionStrategy(
                summarizerClient,
                CompactionTriggers.TokensExceed(Math.Max(64, summarizeThresholdTokens)),
                minimumPreservedGroups: 2);
            var msgSummarizer = new SummarizationCompactionStrategy(
                summarizerClient,
                CompactionTriggers.MessagesExceed(Math.Max(6, summarizeMessageThreshold)),
                minimumPreservedGroups: 2);

            stages.Add(onSummaryPersisted is null
                ? tokenSummarizer
                : new CheckpointingCompactionStrategy(tokenSummarizer, onSummaryPersisted));
            stages.Add(onSummaryPersisted is null
                ? msgSummarizer
                : new CheckpointingCompactionStrategy(msgSummarizer, onSummaryPersisted));
        }

        stages.Add(new ContextWindowCompactionStrategy(
            maxContextWindowTokens: Math.Max(4_096, maxContextWindowTokens),
            maxOutputTokens: Math.Max(512, maxOutputTokens)));

        return new PipelineCompactionStrategy(stages);
    }

    public static CompactionProvider CreateProvider(
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        ILoggerFactory? loggerFactory = null)
        => new(
            CreateStrategy(
                summarizerClient,
                summarizeThresholdTokens,
                summarizeMessageThreshold,
                maxContextWindowTokens,
                maxOutputTokens,
                onSummaryPersisted),
            stateKey: "ino.compaction",
            loggerFactory: loggerFactory);

    public static async Task<IReadOnlyList<ChatMessage>> CompactMessagesAsync(
        IEnumerable<ChatMessage> messages,
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        var strategy = CreateStrategy(
            summarizerClient,
            summarizeThresholdTokens,
            summarizeMessageThreshold,
            maxContextWindowTokens,
            maxOutputTokens,
            onSummaryPersisted);

        var compacted = await CompactionProvider.CompactAsync(strategy, messages, logger, ct).ConfigureAwait(false);
        return compacted as IReadOnlyList<ChatMessage> ?? [.. compacted];
    }

    private sealed class CheckpointingCompactionStrategy(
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

            string? summaryText = null;
            foreach (var group in index.Groups)
            {
                if (group is { IsExcluded: false, Kind: CompactionGroupKind.Summary })
                {
                    summaryText = string.Join(
                        "\n",
                        group.Messages.Select(static m => m.Text).Where(static t => !string.IsNullOrWhiteSpace(t))).Trim();
                    if (summaryText.Length > 0)
                    {
                        break;
                    }
                }
            }

            summaryText ??= index.GetIncludedMessages()
                .FirstOrDefault(static m => m.Role == ChatRole.System && !string.IsNullOrWhiteSpace(m.Text))
                ?.Text?.Trim();

            if (!string.IsNullOrWhiteSpace(summaryText)
                && !string.Equals(summaryText, _lastPersistedSummary, StringComparison.Ordinal))
            {
                _lastPersistedSummary = summaryText;
                await onSummaryPersisted(summaryText, ct).ConfigureAwait(false);
            }

            return true;
        }
    }
}
