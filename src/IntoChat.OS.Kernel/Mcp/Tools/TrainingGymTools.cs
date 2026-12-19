using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class TrainingGymTools(
    INeuronProxies brain,
    McpCaller caller,
    ILogger<TrainingGymTools> logger,
    IHttpContextAccessor? httpContextAccessor = null) : KernelToolBase(caller, logger, httpContextAccessor)
{
    internal const string RunEpochName = "gym_run_epoch";
    internal const string RecordVerdictName = "gym_record_verdict";
    internal const string EvalHeldOutName = "gym_eval_heldout";
    internal const string ReadScorecardsName = "gym_read_scorecards";
    internal const string RecordTurnOutcomeName = "record_turn_outcome";
    internal const string RecordDecisionFeedbackName = "record_decision_feedback";

    private const int MinSlotCount = 1;
    private const int MaxSlotCount = 16;

    private ITrainingGym Gym(string tool)
        => brain.Get<ITrainingGym>(new NeuronId(AuthorizeBrain(tool), "ai.training-gym", ITrainingGym.DefaultKey));

    [McpServerTool(Name = RunEpochName), Description("Run a Training Gym curriculum epoch over the supplied episodes (optionally filtering by domain and validating parallel slot count), returning a BrainIntelligenceScorecard.")]
    public Task<CallToolResult> RunEpoch(
        [Description("Epoch index (0-based or 1-based).")] int epoch,
        [Description("Curriculum episodes to run in this training epoch.")] CurriculumEpisode[] episodes,
        [Description("Optional domain filter (for example 'csharp-ddd', 'mslearn', or 'remove-bg').")] string? domain = null,
        [Description("Optional parallel compartment slot budget (1..16).")] int? slotCount = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<TrainingGymTools>(async () =>
        {
            ValidateEpochArgs(epoch, episodes, slotCount);
            var filtered = FilterEpisodes(episodes, domain, splitFilter: null);
            if (filtered.Length == 0)
            {
                throw new ArgumentException("At least one curriculum episode is required for gym_run_epoch.", nameof(episodes));
            }

            var scorecard = await Gym(RunEpochName).RunEpoch(epoch, filtered, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(scorecard, KernelMcpJsonContext.Default.BrainIntelligenceScorecard);
        });

    [McpServerTool(Name = RecordVerdictName), Description("Record one verifiable episode verdict for calibration, System-1 learning, and scorecard tracking.")]
    public Task<CallToolResult> RecordVerdict(
        [Description("Verifiable episode verdict to record.")] EpisodeVerdict verdict,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<TrainingGymTools>(async () =>
        {
            ArgumentNullException.ThrowIfNull(verdict);
            ArgumentException.ThrowIfNullOrWhiteSpace(verdict.EpisodeId);
            await Gym(RecordVerdictName).RecordVerdict(verdict, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(verdict, KernelMcpJsonContext.Default.EpisodeVerdict);
        });

    [McpServerTool(Name = EvalHeldOutName), Description("Evaluate HeldOutReport curriculum episodes with learning frozen and return the held-out BrainIntelligenceScorecard.")]
    public Task<CallToolResult> EvalHeldOut(
        [Description("Epoch index being evaluated.")] int epoch,
        [Description("HeldOutReport curriculum episodes to evaluate.")] CurriculumEpisode[] episodes,
        [Description("Optional domain filter.")] string? domain = null,
        CancellationToken cancellationToken = default)
        => ExecuteAsync<TrainingGymTools>(async () =>
        {
            ValidateEpochArgs(epoch, episodes, slotCount: null);
            var heldOut = FilterEpisodes(episodes, domain, CurriculumSplit.HeldOutReport);
            if (heldOut.Length == 0)
            {
                throw new ArgumentException("At least one HeldOutReport curriculum episode is required for gym_eval_heldout.", nameof(episodes));
            }

            var scorecard = await Gym(EvalHeldOutName).EvaluateHeldOut(epoch, heldOut, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(scorecard, KernelMcpJsonContext.Default.BrainIntelligenceScorecard);
        });

    [McpServerTool(Name = ReadScorecardsName), Description("Read recorded BrainIntelligenceScorecard snapshots across training epochs.")]
    public Task<CallToolResult> ReadScorecards(CancellationToken cancellationToken = default)
        => ExecuteAsync<TrainingGymTools>(async () =>
        {
            var scorecards = await Gym(ReadScorecardsName).ReadScorecards(cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(scorecards, KernelMcpJsonContext.Default.BrainIntelligenceScorecardArray);
        });

    [McpServerTool(Name = RecordTurnOutcomeName), Description("Record closed-loop +1.0/-1.0 turn outcome feedback into IDecisionGate and Graph B IResonanceField, triggering Venn head recompilation when thresholds are met.")]
    public Task<CallToolResult> RecordTurnOutcome(
        [Description("Decision or skill domain (for example 'intochat/codebase-guardian' or 'csharp.review-and-antipattern-gate').")] string domain,
        [Description("Turn prompt or context text associated with the decision.")] string contextText,
        [Description("Chosen action or route (for example 'reject-swallow-catch' or 'use-orleans-grain-single-writer').")] string action,
        [Description("Closed-loop outcome score in [-1.0, +1.0] (+1.0 for good/pass, -1.0 for bad/reject).")] double outcomeScore,
        [Description("Optional turn receipt TurnId to correlate in Graph B.")] string? turnId = null,
        CancellationToken cancellationToken = default)
        => RecordOutcomeCoreAsync(RecordTurnOutcomeName, domain, contextText, action, outcomeScore, turnId, cancellationToken);

    [McpServerTool(Name = RecordDecisionFeedbackName), Description("Record closed-loop +1.0/-1.0 decision feedback into IDecisionGate and Graph B IResonanceField.")]
    public Task<CallToolResult> RecordDecisionFeedback(
        [Description("Decision or skill domain.")] string domain,
        [Description("Decision context text.")] string contextText,
        [Description("Chosen action or route.")] string action,
        [Description("Outcome score (+1.0 or -1.0).")] double outcomeScore,
        [Description("Optional turn ID.")] string? turnId = null,
        CancellationToken cancellationToken = default)
        => RecordOutcomeCoreAsync(RecordDecisionFeedbackName, domain, contextText, action, outcomeScore, turnId, cancellationToken);

    private Task<CallToolResult> RecordOutcomeCoreAsync(
        string toolName, string domain, string contextText, string action, double outcomeScore, string? turnId, CancellationToken cancellationToken)
        => ExecuteAsync<TrainingGymTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(domain);
            ArgumentException.ThrowIfNullOrWhiteSpace(action);

            var brainId = AuthorizeBrain(toolName);
            var cleanDomain = domain.Trim();
            var cleanAction = action.Trim();
            var score = Math.Clamp(outcomeScore, -1.0, 1.0);
            var gate = brain.Get<IDecisionGate>(new NeuronId(brainId, "ai.decision-gate", IDecisionGate.DefaultKey));
            var result = await gate
                .RecordOutcomeWithReceiptAsync(new DecisionOutcome(cleanDomain, contextText ?? string.Empty, cleanAction, score), cancellationToken)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            await TryPropagateGraphFeedbackAsync(brainId, toolName, cleanDomain, cleanAction, score, turnId, cancellationToken).ConfigureAwait(false);
            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DecisionOutcomeResult);
        });

    private async Task TryPropagateGraphFeedbackAsync(
        BrainId brainId, string toolName, string cleanDomain, string cleanAction, double score, string? turnId, CancellationToken ct)
    {
        try
        {
            var resonance = brain.Get<IResonanceField>(new NeuronId(brainId, "ai.resonance", IResonanceField.DefaultKey));
            var targetKnot = !string.IsNullOrWhiteSpace(turnId) ? $"zettel:turn:{turnId.Trim()}" : $"zettel:feedback:{cleanDomain}:{cleanAction}";
            if (score >= 0)
            {
                _ = await resonance.Observe(new KnotObservation(
                    targetKnot, KnotModality.StablePattern, null, $"feedback/{cleanDomain}",
                    [$"domain:{cleanDomain}", $"action:{cleanAction}"],
                    OutcomeScore: (float)Math.Clamp(score, 0.1, 1.3),
                    Summary: $"MCP feedback +{score:0.0}: {cleanAction} ({cleanDomain})"), ct).WaitAsync(ct).ConfigureAwait(false);
                return;
            }

            _ = await resonance.Inhibit(new KnotInhibition(
                $"ctx:mcp-reject:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                [targetKnot, $"action:{cleanAction}"], -1.0f, $"MCP feedback {score:0.0}: {cleanAction} ({cleanDomain})"), ct)
                .WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
        {
            Logger.LogDebug(ex, "Optional Graph B feedback propagation skipped during {Tool}.", toolName);
        }
    }

    private static void ValidateEpochArgs(int epoch, CurriculumEpisode[] episodes, int? slotCount)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        if (epoch < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(epoch), "Epoch must be non-negative.");
        }

        if (slotCount is < MinSlotCount or > MaxSlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slotCount), $"Slot count must be between {MinSlotCount} and {MaxSlotCount}.");
        }
    }

    private static CurriculumEpisode[] FilterEpisodes(CurriculumEpisode[] episodes, string? domain, CurriculumSplit? splitFilter)
    {
        var trimmedDomain = string.IsNullOrWhiteSpace(domain) ? null : domain.Trim();
        return episodes
            .Where(e => e is not null
                && (splitFilter is null || e.Split == splitFilter)
                && (trimmedDomain is null || string.Equals(e.Domain, trimmedDomain, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }
}
