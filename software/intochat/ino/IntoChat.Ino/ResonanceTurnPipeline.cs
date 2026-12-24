using System.Diagnostics;
using IntoChat.Chat.Contracts;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Modules.Apps.Scripts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace IntoChat.Ino;

public sealed record ResonanceTurnRequest(
    string BrainId,
    string Prompt,
    string? Instructions = null,
    string? EnvironmentAnchor = null,
    IReadOnlyCollection<string>? RequiredCapabilities = null,
    IResonanceField? ResonanceField = null,
    IBrainMemory? BrainMemory = null,
    IBehaviorHost? BehaviorHost = null,
    IConversation? Conversation = null,
    IChatClient? ChatClient = null);

public sealed record ResonanceTurnResult(
    string ReplyText,
    string? ModelId,
    GiTurnReceipt Receipt,
    CapabilityGapAdvisory Advisory);

public sealed class ResonanceTurnPipeline
{
    private readonly CognitiveTurnPreflight _preflight;
    private readonly CapabilityGapAdvisor _advisor;
    private readonly IOptions<InoOptions> _options;
    private readonly TimeProvider _time;

    public ResonanceTurnPipeline(
        CognitiveTurnPreflight preflight,
        CapabilityGapAdvisor advisor,
        IOptions<InoOptions> options,
        TimeProvider? time = null)
    {
        _preflight = preflight ?? throw new ArgumentNullException(nameof(preflight));
        _advisor = advisor ?? throw new ArgumentNullException(nameof(advisor));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
    }

    public async Task<ResonanceTurnResult> ExecuteTurnAsync(
        ResonanceTurnRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var opts = _options.Value;
        var sw = Stopwatch.StartNew();

        var preflightResult = await _preflight.PrepareAsync(
            new CognitivePreflightRequest(
                BrainId: request.BrainId,
                Query: request.Prompt,
                EnvironmentAnchor: request.EnvironmentAnchor,
                ResonanceField: request.ResonanceField,
                BrainMemory: request.BrainMemory,
                BehaviorHost: request.BehaviorHost,
                SystemOneThreshold: opts.SystemOneConfidenceThreshold,
                MaxWokenZettels: opts.MaxWokenZettels),
            cancellationToken).ConfigureAwait(false);

        var advisory = _advisor.Evaluate(preflightResult, request.RequiredCapabilities);
        var contextProvider = new ResonanceContextProvider(preflightResult, advisory);
        var contextInstructions = contextProvider.BuildInstructions();

        var messages = new List<ChatMessage>(3);
        var combinedSystem = CombineSystemPrompt(request.Instructions, contextInstructions);
        if (!string.IsNullOrWhiteSpace(combinedSystem))
        {
            messages.Add(new ChatMessage(ChatRole.System, combinedSystem));
        }

        messages.Add(new ChatMessage(ChatRole.User, request.Prompt));

        string replyText;
        string? modelId;
        bool usedFastPath;

        if (request.ChatClient is not null)
        {
            using var fastPathClient = new SystemOneFastPathChatClient(
                request.ChatClient,
                preflightResult,
                opts.EnableSystemOneFastPath);
            var response = await fastPathClient
                .GetResponseAsync(messages, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            replyText = response.Text ?? string.Empty;
            modelId = response.ModelId;
            usedFastPath = fastPathClient.UsedSystemOneFastPath;
        }
        else if (opts.EnableSystemOneFastPath && preflightResult.CanUseSystemOneFastPath && preflightResult.FastPathReply is not null)
        {
            replyText = preflightResult.FastPathReply;
            modelId = $"gi-system1:{preflightResult.FastPathRoute}";
            usedFastPath = true;
        }
        else
        {
            replyText = preflightResult.PlaybookInstructions is not null
                ? $"[ino-local] {preflightResult.PlaybookInstructions}"
                : $"[ino-local] {request.Prompt}";
            modelId = "ino-local-fallback";
            usedFastPath = false;
        }

        sw.Stop();

        if (request.Conversation is not null && !string.IsNullOrWhiteSpace(replyText))
        {
            var replyId = await request.Conversation.BeginReplyAsync("ino", ct: cancellationToken).ConfigureAwait(false);
            await request.Conversation.StreamDeltaAsync(replyId, replyText, cancellationToken).ConfigureAwait(false);
            await request.Conversation.CompleteReplyAsync(replyId, cancellationToken).ConfigureAwait(false);
        }

        var receipt = new GiTurnReceipt(
            TurnId: Guid.NewGuid().ToString("N"),
            TimestampUtc: _time.GetUtcNow(),
            UsedSystemOneFastPath: usedFastPath,
            ExecutionPath: usedFastPath ? "system-1-fast-path" : "system-2-assisted",
            DecisionGateMode: usedFastPath ? "VennCompiled" : "Abstain",
            ActiveVennHeadId: preflightResult.FastPathRoute,
            SelectedRoute: preflightResult.FastPathRoute ?? "system-2",
            Confidence: preflightResult.Confidence,
            GateLatencyMs: sw.Elapsed.TotalMilliseconds,
            WokenZettelCount: preflightResult.WokenZettelIds.Length,
            WokenZettelIds: preflightResult.WokenZettelIds,
            StoredEntityIds: [],
            EstimatedTokensOffloaded: usedFastPath ? Math.Max(256, replyText.Length / 4) : 0,
            ActiveSkillIds: preflightResult.ActiveSkillIds,
            OutcomeStatus: "Completed",
            TriggeredRecompile: false,
            AutoCompileVersion: 1);

        return new ResonanceTurnResult(replyText, modelId, receipt, advisory);
    }

    private static string? CombineSystemPrompt(string? explicitInstructions, string? contextInstructions)
    {
        if (string.IsNullOrWhiteSpace(explicitInstructions)) { return contextInstructions; }
        if (string.IsNullOrWhiteSpace(contextInstructions)) { return explicitInstructions; }
        return $"{explicitInstructions}\n\n{contextInstructions}";
    }
}
