using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

/// <summary>
/// Computed token budget for <see cref="Microsoft.Agents.AI.Compaction"/> after subtracting system instructions,
/// knowledge messages, active tool JSON schemas, and output-token reserve from the active model's real context window.
/// </summary>
internal readonly record struct TurnCompactionBudget(
    int ModelContextWindowTokens,
    int EstimatedNonHistoryOverheadTokens,
    int AvailableHistoryWindowTokens,
    int MaxOutputTokens,
    int SummarizeThresholdTokens,
    int SummarizeMessageThreshold,
    int PreserveToolResultGroups,
    int MaxToolResultChars);

/// <summary>
/// Builds idiomatic <see cref="Microsoft.Agents.AI.Compaction"/> pipelines (<see cref="CompactionProvider"/> +
/// <see cref="PipelineCompactionStrategy"/>) for agent turns, evicting stale tool payloads first, summarizing
/// overflowing history onto durable per-conversation checkpoints, and bounding the final context window.
/// </summary>
internal static class TurnCompactionFactory
{
    public const int DefaultMaxContextWindowTokens = 128_000;
    public const int DefaultLocalContextWindowTokens = 32_768;
    public const int DefaultMaxOutputTokens = 8_192;
    public const int DefaultSummarizeThresholdTokens = 32_000;
    public const int DefaultSummarizeMessageThreshold = 36;

    /// <summary>
    /// Computes an accurate, model-aware and tool-schema-aware history compaction budget so neither 16k/32k local GGUF
    /// runtimes (<c>llama-server</c> / <c>Ollama</c>) nor 128k+ cloud models ever overflow their prompt context window.
    /// </summary>
    public static TurnCompactionBudget CalculateBudget(
        ResolvedModel? resolvedModel,
        ModelDescriptor? descriptor,
        string? instructions,
        IReadOnlyList<AITool>? activeTools,
        IReadOnlyList<ChatMessage>? knowledgeMessages = null)
    {
        var modelWindow = ResolveModelContextWindowTokens(resolvedModel, descriptor);
        var isTightWindow = modelWindow <= 40_960;

        var configuredOutput = descriptor?.MaximumOutputTokens is > 0 and <= int.MaxValue
            ? (int)descriptor.MaximumOutputTokens.Value
            : resolvedModel?.MaxOutputTokens ?? (isTightWindow ? 2_048 : DefaultMaxOutputTokens);
        var maxOutputTokens = Math.Clamp(
            configuredOutput,
            512,
            Math.Max(1_024, modelWindow / (isTightWindow ? 8 : 4)));

        var overheadTokens = EstimatePromptOverheadTokens(instructions, activeTools, knowledgeMessages);

        // Reserve a 10% tokenizer variance margin (minimum 1,024 tokens) so GGUF BPE tokenization never trips HTTP 400.
        var safetyMarginTokens = Math.Max(1_024, modelWindow / 10);
        var availableHistoryWindow = Math.Max(
            2_560,
            modelWindow - overheadTokens - safetyMarginTokens);

        var netPromptHistoryBudget = Math.Max(1_536, availableHistoryWindow - maxOutputTokens);
        var summarizeThresholdTokens = isTightWindow
            ? Math.Max(1_024, (int)(netPromptHistoryBudget * 0.60))
            : Math.Min(DefaultSummarizeThresholdTokens, Math.Max(2_048, (int)(netPromptHistoryBudget * 0.65)));

        var summarizeMessageThreshold = modelWindow switch
        {
            <= 16_384 => 10,
            <= 40_960 => 14,
            _ => DefaultSummarizeMessageThreshold,
        };

        var preserveToolGroups = isTightWindow ? 1 : 2;
        var maxToolResultChars = modelWindow switch
        {
            <= 16_384 => 6_000,
            <= 40_960 => 10_000,
            _ => 32_000,
        };

        return new TurnCompactionBudget(
            ModelContextWindowTokens: modelWindow,
            EstimatedNonHistoryOverheadTokens: overheadTokens,
            AvailableHistoryWindowTokens: availableHistoryWindow,
            MaxOutputTokens: maxOutputTokens,
            SummarizeThresholdTokens: summarizeThresholdTokens,
            SummarizeMessageThreshold: summarizeMessageThreshold,
            PreserveToolResultGroups: preserveToolGroups,
            MaxToolResultChars: maxToolResultChars);
    }

    public static int ResolveModelContextWindowTokens(ResolvedModel? resolvedModel, ModelDescriptor? descriptor)
    {
        if (descriptor?.ContextWindowTokens is { } descCtx and > 0)
        {
            return (int)Math.Clamp(descCtx, 4_096, 1_048_576);
        }

        if (!string.IsNullOrWhiteSpace(resolvedModel?.Model)
            && KnownModels.Find(resolvedModel.Model) is { ContextWindowTokens: { } cardCtx and > 0 })
        {
            return Math.Clamp(cardCtx, 4_096, 1_048_576);
        }

        return resolvedModel?.Provider is AiProvider.Device or AiProvider.LlamaCpp or AiProvider.Ollama or AiProvider.FoundryLocal
            ? DefaultLocalContextWindowTokens
            : DefaultMaxContextWindowTokens;
    }

    public static int EstimatePromptOverheadTokens(
        string? instructions,
        IReadOnlyList<AITool>? activeTools,
        IReadOnlyList<ChatMessage>? knowledgeMessages = null)
    {
        long totalChars = 0;
        if (!string.IsNullOrEmpty(instructions))
        {
            totalChars += instructions.Length + 64;
        }

        if (knowledgeMessages is { Count: > 0 })
        {
            foreach (var msg in knowledgeMessages)
            {
                if (!string.IsNullOrEmpty(msg.Text))
                {
                    totalChars += msg.Text.Length + 48;
                }
            }
        }

        var toolCount = 0;
        if (activeTools is { Count: > 0 })
        {
            foreach (var tool in activeTools)
            {
                toolCount++;
                totalChars += (tool.Name?.Length ?? 0) + (tool.Description?.Length ?? 0) + 96;
                if (tool is AIFunction fn)
                {
                    var rawSchema = fn.JsonSchema.ValueKind != System.Text.Json.JsonValueKind.Undefined
                        ? fn.JsonSchema.GetRawText()
                        : string.Empty;
                    totalChars += rawSchema.Length;
                }
            }
        }

        // JSON tool schemas tokenize denser than prose (~3.2 chars/token + ~18 structural tokens per tool definition).
        var charTokens = (int)((totalChars + 2) / 3);
        return charTokens + (toolCount * 18);
    }

    public static string ClipToolPayloadIfNeeded(string serialized, int maxChars)
    {
        if (string.IsNullOrEmpty(serialized) || maxChars <= 256 || serialized.Length <= maxChars)
        {
            return serialized;
        }

        var headLen = maxChars * 3 / 4;
        var tailLen = Math.Max(128, maxChars - headLen - 96);
        if (headLen + tailLen >= serialized.Length)
        {
            return serialized;
        }

        var omitted = serialized.Length - headLen - tailLen;
        return string.Concat(
            serialized.AsSpan(0, headLen),
            $"\n...[compacted {omitted} chars to fit model context window]...\n",
            serialized.AsSpan(serialized.Length - tailLen, tailLen));
    }

    public static CompactionStrategy CreateStrategy(
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        int preserveToolResultGroups = 2,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null)
    {
        var preservedGroups = Math.Max(1, preserveToolResultGroups);
        var stages = new List<CompactionStrategy>(4)
        {
            new ToolResultCompactionStrategy(
                CompactionTriggers.GroupsExceed(preservedGroups),
                minimumPreservedGroups: preservedGroups),
        };

        if (summarizerClient is not null)
        {
            var tokenSummarizer = new SummarizationCompactionStrategy(
                summarizerClient,
                CompactionTriggers.TokensExceed(Math.Max(64, summarizeThresholdTokens)),
                minimumPreservedGroups: preservedGroups);
            var msgSummarizer = new SummarizationCompactionStrategy(
                summarizerClient,
                CompactionTriggers.MessagesExceed(Math.Max(4, summarizeMessageThreshold)),
                minimumPreservedGroups: preservedGroups);

            stages.Add(onSummaryPersisted is null
                ? tokenSummarizer
                : new CheckpointingCompactionStrategy(tokenSummarizer, onSummaryPersisted));
            stages.Add(onSummaryPersisted is null
                ? msgSummarizer
                : new CheckpointingCompactionStrategy(msgSummarizer, onSummaryPersisted));
        }

        var safeWindow = Math.Max(2_048, maxContextWindowTokens);
        var safeOutput = Math.Clamp(maxOutputTokens, 256, Math.Max(512, safeWindow / 2));
        stages.Add(new ContextWindowCompactionStrategy(
            maxContextWindowTokens: safeWindow,
            maxOutputTokens: safeOutput));

        return new PipelineCompactionStrategy(stages);
    }

    public static CompactionProvider CreateProvider(
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        int preserveToolResultGroups = 2,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        ILoggerFactory? loggerFactory = null)
        => new(
            CreateStrategy(
                summarizerClient,
                summarizeThresholdTokens,
                summarizeMessageThreshold,
                maxContextWindowTokens,
                maxOutputTokens,
                preserveToolResultGroups,
                onSummaryPersisted),
            stateKey: "ino.compaction",
            loggerFactory: loggerFactory);

    public static CompactionProvider CreateProvider(
        TurnCompactionBudget budget,
        IChatClient? summarizerClient = null,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        ILoggerFactory? loggerFactory = null)
        => CreateProvider(
            summarizerClient: summarizerClient,
            summarizeThresholdTokens: budget.SummarizeThresholdTokens,
            summarizeMessageThreshold: budget.SummarizeMessageThreshold,
            maxContextWindowTokens: budget.AvailableHistoryWindowTokens,
            maxOutputTokens: budget.MaxOutputTokens,
            preserveToolResultGroups: budget.PreserveToolResultGroups,
            onSummaryPersisted: onSummaryPersisted,
            loggerFactory: loggerFactory);

    public static async Task<IReadOnlyList<ChatMessage>> CompactMessagesAsync(
        IEnumerable<ChatMessage> messages,
        IChatClient? summarizerClient = null,
        int summarizeThresholdTokens = DefaultSummarizeThresholdTokens,
        int summarizeMessageThreshold = DefaultSummarizeMessageThreshold,
        int maxContextWindowTokens = DefaultMaxContextWindowTokens,
        int maxOutputTokens = DefaultMaxOutputTokens,
        int preserveToolResultGroups = 2,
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
            preserveToolResultGroups,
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
