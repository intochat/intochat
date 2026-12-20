using IntoChat.OS.Modules.AI.Inference;
using IntoChat.OS.Modules.AI.Models;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Agents;

internal readonly record struct TurnCompactionBudget(
    int ModelContextWindowTokens,
    int EstimatedNonHistoryOverheadTokens,
    int AvailableHistoryWindowTokens,
    int MaxOutputTokens,
    int SummarizeThresholdTokens,
    int SummarizeMessageThreshold,
    int PreserveToolResultGroups,
    int MaxToolResultChars);

internal static class TurnCompactionFactory
{
    public const int DefaultMaxContextWindowTokens = 128_000;
    public const int DefaultLocalContextWindowTokens = 32_768;
    public const int DefaultMaxOutputTokens = 8_192;
    public const int DefaultSummarizeThresholdTokens = 32_000;
    public const int DefaultSummarizeMessageThreshold = 36;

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
        var maxOutputTokens = Math.Clamp(configuredOutput, 512, Math.Max(1_024, modelWindow / (isTightWindow ? 8 : 4)));
        var overheadTokens = EstimatePromptOverheadTokens(instructions, activeTools, knowledgeMessages);
        var availableHistoryWindow = Math.Max(2_560, modelWindow - overheadTokens - Math.Max(1_024, modelWindow / 10));
        var netPromptHistoryBudget = Math.Max(1_536, availableHistoryWindow - maxOutputTokens);
        var summarizeThresholdTokens = isTightWindow
            ? Math.Max(1_024, (int)(netPromptHistoryBudget * 0.60))
            : Math.Min(DefaultSummarizeThresholdTokens, Math.Max(2_048, (int)(netPromptHistoryBudget * 0.65)));

        return new TurnCompactionBudget(
            ModelContextWindowTokens: modelWindow,
            EstimatedNonHistoryOverheadTokens: overheadTokens,
            AvailableHistoryWindowTokens: availableHistoryWindow,
            MaxOutputTokens: maxOutputTokens,
            SummarizeThresholdTokens: summarizeThresholdTokens,
            SummarizeMessageThreshold: ResolveMessageThreshold(modelWindow),
            PreserveToolResultGroups: isTightWindow ? 1 : 2,
            MaxToolResultChars: ResolveMaxToolResultChars(modelWindow));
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
        long totalChars = string.IsNullOrEmpty(instructions) ? 0 : instructions.Length + 64;
        if (knowledgeMessages is { Count: > 0 })
        {
            totalChars += knowledgeMessages.Where(static m => !string.IsNullOrEmpty(m.Text)).Sum(static m => (long)m.Text!.Length + 48);
        }

        var toolCount = activeTools?.Count ?? 0;
        if (activeTools is { Count: > 0 })
        {
            totalChars += activeTools.Sum(EstimateToolChars);
        }

        return (int)((totalChars + 2) / 3) + (toolCount * 18);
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
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        Func<string, Flutter.Conversations.EntryId?, CancellationToken, Task>? onCheckpointPersisted = null)
    {
        var preservedGroups = Math.Max(1, preserveToolResultGroups);
        var stages = new List<CompactionStrategy>(3)
        {
            new ToolResultCompactionStrategy(CompactionTriggers.GroupsExceed(preservedGroups), minimumPreservedGroups: preservedGroups),
        };

        if (summarizerClient is not null)
        {
            var trigger = CompactionTriggers.Any(
                CompactionTriggers.TokensExceed(Math.Max(64, summarizeThresholdTokens)),
                CompactionTriggers.MessagesExceed(Math.Max(4, summarizeMessageThreshold)));
            AddSummarizerStage(stages, summarizerClient, trigger, preservedGroups, onSummaryPersisted, onCheckpointPersisted);
        }

        var safeWindow = Math.Max(2_048, maxContextWindowTokens);
        var safeOutput = Math.Clamp(maxOutputTokens, 256, Math.Max(512, safeWindow / 2));
        stages.Add(new ContextWindowCompactionStrategy(maxContextWindowTokens: safeWindow, maxOutputTokens: safeOutput));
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
        ILoggerFactory? loggerFactory = null,
        Func<string, Flutter.Conversations.EntryId?, CancellationToken, Task>? onCheckpointPersisted = null)
        => new(
            CreateStrategy(summarizerClient, summarizeThresholdTokens, summarizeMessageThreshold, maxContextWindowTokens, maxOutputTokens, preserveToolResultGroups, onSummaryPersisted, onCheckpointPersisted),
            stateKey: "ino.compaction",
            loggerFactory: loggerFactory);

    public static CompactionProvider CreateProvider(
        TurnCompactionBudget budget,
        IChatClient? summarizerClient = null,
        Func<string, CancellationToken, Task>? onSummaryPersisted = null,
        ILoggerFactory? loggerFactory = null,
        Func<string, Flutter.Conversations.EntryId?, CancellationToken, Task>? onCheckpointPersisted = null)
        => CreateProvider(
            summarizerClient: summarizerClient,
            summarizeThresholdTokens: budget.SummarizeThresholdTokens,
            summarizeMessageThreshold: budget.SummarizeMessageThreshold,
            maxContextWindowTokens: budget.AvailableHistoryWindowTokens,
            maxOutputTokens: budget.MaxOutputTokens,
            preserveToolResultGroups: budget.PreserveToolResultGroups,
            onSummaryPersisted: onSummaryPersisted,
            loggerFactory: loggerFactory,
            onCheckpointPersisted: onCheckpointPersisted);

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
        CancellationToken ct = default,
        Func<string, Flutter.Conversations.EntryId?, CancellationToken, Task>? onCheckpointPersisted = null)
    {
        var strategy = CreateStrategy(
            summarizerClient,
            summarizeThresholdTokens,
            summarizeMessageThreshold,
            maxContextWindowTokens,
            maxOutputTokens,
            preserveToolResultGroups,
            onSummaryPersisted,
            onCheckpointPersisted);

        var compacted = await CompactionProvider.CompactAsync(strategy, messages, logger, ct).ConfigureAwait(false);
        return compacted as IReadOnlyList<ChatMessage> ?? [.. compacted];
    }

    private static int ResolveMessageThreshold(int modelWindow) => modelWindow switch
    {
        <= 16_384 => 10,
        <= 40_960 => 14,
        _ => DefaultSummarizeMessageThreshold,
    };

    private static int ResolveMaxToolResultChars(int modelWindow) => modelWindow switch
    {
        <= 16_384 => 6_000,
        <= 40_960 => 10_000,
        _ => 32_000,
    };

    private static long EstimateToolChars(AITool tool)
    {
        var chars = (long)(tool.Name?.Length ?? 0) + (tool.Description?.Length ?? 0) + 96;
        if (tool is AIFunction fn && fn.JsonSchema.ValueKind != System.Text.Json.JsonValueKind.Undefined)
        {
            chars += fn.JsonSchema.GetRawText().Length;
        }

        return chars;
    }

    private static void AddSummarizerStage(
        List<CompactionStrategy> stages,
        IChatClient client,
        CompactionTrigger trigger,
        int preservedGroups,
        Func<string, CancellationToken, Task>? onSummaryPersisted,
        Func<string, Flutter.Conversations.EntryId?, CancellationToken, Task>? onCheckpointPersisted)
    {
        var strategy = new SummarizationCompactionStrategy(client, trigger, minimumPreservedGroups: preservedGroups);
        stages.Add(onCheckpointPersisted is not null
            ? new CheckpointingCompactionStrategy(strategy, onCheckpointPersisted)
            : onSummaryPersisted is not null ? new CheckpointingCompactionStrategy(strategy, onSummaryPersisted) : strategy);
    }
}
