using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using IntoChat.OS.Modules.Identity.Edge;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace IntoChat.OS.Kernel.Mcp.Tools;

/// <summary>
/// First-class MCP Training Gym tools backed by <see cref="ITrainingGym"/> so the adversarial
/// Cognitive Gym verifier and agent harnesses can drive curriculum epochs, record verifiable
/// episode verdicts, evaluate held-out splits with learning frozen, and read per-epoch scorecards.
/// </summary>
[McpServerToolType]
[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods)]
internal sealed class TrainingGymTools(
    INeuronProxies brain,
    McpCaller caller,
    IHttpContextAccessor? httpContextAccessor = null,
    ILogger<TrainingGymTools>? logger = null)
{
    internal const string RunEpochName = "gym_run_epoch";
    internal const string RecordVerdictName = "gym_record_verdict";
    internal const string EvalHeldOutName = "gym_eval_heldout";
    internal const string ReadScorecardsName = "gym_read_scorecards";
    internal const string RecordTurnOutcomeName = "record_turn_outcome";
    internal const string RecordDecisionFeedbackName = "record_decision_feedback";

    private const int MinSlotCount = 1;
    private const int MaxSlotCount = 16;

    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<TrainingGymTools>.Instance;

    private BrainId AuthorizeBrain(string tool)
    {
        var stamped = caller.Stamp(tool);
        if (GuestSurface.Is(stamped)
            || stamped.For is null
            || stamped.RemoteVerified
            || !BrainScope.IsValidId(stamped.Brain.Value))
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        var isOwnerStanding = stamped.Standing == Standing.Owner;
        var isLocalPresenceCaller = !isOwnerStanding && IsValidLocalPresenceSession(httpContextAccessor?.HttpContext);
        if (!isOwnerStanding && !isLocalPresenceCaller)
        {
            throw new UnauthorizedAccessException($"'{tool}' requires an authenticated owner-scoped non-guest brain caller.");
        }

        return stamped.Brain;
    }

    private ITrainingGym Gym(string tool)
        => brain.Get<ITrainingGym>(new NeuronId(AuthorizeBrain(tool), "ai.training-gym", ITrainingGym.DefaultKey));

    private static bool IsValidLocalPresenceSession(HttpContext? http)
    {
        if (http is null)
        {
            return false;
        }

        if (EdgeSession.Current(http) is not { Proof: var proof }
            || !string.Equals(proof, CallerProofKinds.Presence, StringComparison.Ordinal))
        {
            return false;
        }

        if (http.Request.Headers.ContainsKey("Forwarded") || http.Request.Headers.ContainsKey("CF-Connecting-IP"))
        {
            return false;
        }

        if (http.Connection.RemoteIpAddress is not { } ip)
        {
            return false;
        }

        return IPAddress.IsLoopback(ip) || (ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()));
    }

    [McpServerTool(Name = RunEpochName), Description("Run a Training Gym curriculum epoch over the supplied episodes (optionally filtering by domain and validating parallel slot count), returning a BrainIntelligenceScorecard.")]
    public Task<CallToolResult> RunEpoch(
        [Description("Epoch index (0-based or 1-based).")] int epoch,
        [Description("Curriculum episodes to run in this training epoch.")] CurriculumEpisode[] episodes,
        [Description("Optional domain filter (for example 'csharp-ddd', 'mslearn', or 'remove-bg').")] string? domain = null,
        [Description("Optional parallel compartment slot budget (1..16).")] int? slotCount = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<TrainingGymTools>(async () =>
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

            var filtered = FilterEpisodes(episodes, domain, splitFilter: null);
            if (filtered.Length == 0)
            {
                throw new ArgumentException("At least one curriculum episode is required for gym_run_epoch.", nameof(episodes));
            }

            var scorecard = await Gym(RunEpochName)
                .RunEpoch(epoch, filtered, cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(scorecard, KernelMcpJsonContext.Default.BrainIntelligenceScorecard);
        }, _logger);

    [McpServerTool(Name = RecordVerdictName), Description("Record one verifiable episode verdict for calibration, System-1 learning, and scorecard tracking.")]
    public Task<CallToolResult> RecordVerdict(
        [Description("Verifiable episode verdict to record.")] EpisodeVerdict verdict,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<TrainingGymTools>(async () =>
        {
            ArgumentNullException.ThrowIfNull(verdict);
            if (string.IsNullOrWhiteSpace(verdict.EpisodeId))
            {
                throw new ArgumentException("Verdict EpisodeId is required.", nameof(verdict));
            }

            await Gym(RecordVerdictName)
                .RecordVerdict(verdict, cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(verdict, KernelMcpJsonContext.Default.EpisodeVerdict);
        }, _logger);

    [McpServerTool(Name = EvalHeldOutName), Description("Evaluate HeldOutReport curriculum episodes with learning frozen and return the held-out BrainIntelligenceScorecard.")]
    public Task<CallToolResult> EvalHeldOut(
        [Description("Epoch index being evaluated.")] int epoch,
        [Description("HeldOutReport curriculum episodes to evaluate.")] CurriculumEpisode[] episodes,
        [Description("Optional domain filter.")] string? domain = null,
        CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<TrainingGymTools>(async () =>
        {
            ArgumentNullException.ThrowIfNull(episodes);
            if (epoch < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(epoch), "Epoch must be non-negative.");
            }

            var heldOut = FilterEpisodes(episodes, domain, CurriculumSplit.HeldOutReport);
            if (heldOut.Length == 0)
            {
                throw new ArgumentException("At least one HeldOutReport curriculum episode is required for gym_eval_heldout.", nameof(episodes));
            }

            var scorecard = await Gym(EvalHeldOutName)
                .EvaluateHeldOut(epoch, heldOut, cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(scorecard, KernelMcpJsonContext.Default.BrainIntelligenceScorecard);
        }, _logger);

    [McpServerTool(Name = ReadScorecardsName), Description("Read recorded BrainIntelligenceScorecard snapshots across training epochs.")]
    public Task<CallToolResult> ReadScorecards(CancellationToken cancellationToken = default)
        => McpToolResults.ExecuteAsync<TrainingGymTools>(async () =>
        {
            var scorecards = await Gym(ReadScorecardsName)
                .ReadScorecards(cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);
            return McpToolResults.Json(scorecards, KernelMcpJsonContext.Default.BrainIntelligenceScorecardArray);
        }, _logger);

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
        string toolName,
        string domain,
        string contextText,
        string action,
        double outcomeScore,
        string? turnId,
        CancellationToken cancellationToken)
        => McpToolResults.ExecuteAsync<TrainingGymTools>(async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(domain);
            ArgumentException.ThrowIfNullOrWhiteSpace(action);

            var brainId = AuthorizeBrain(toolName);
            var cleanDomain = domain.Trim();
            var cleanAction = action.Trim();
            var cleanContext = contextText ?? string.Empty;
            var score = Math.Clamp(outcomeScore, -1.0, 1.0);

            var gate = brain.Get<IDecisionGate>(new NeuronId(brainId, "ai.decision-gate", IDecisionGate.DefaultKey));
            var result = await gate
                .RecordOutcomeWithReceiptAsync(new DecisionOutcome(cleanDomain, cleanContext, cleanAction, score), cancellationToken)
                .WaitAsync(cancellationToken)
                .ConfigureAwait(false);

            try
            {
                var resonance = brain.Get<IResonanceField>(new NeuronId(brainId, "ai.resonance", IResonanceField.DefaultKey));
                var targetKnot = !string.IsNullOrWhiteSpace(turnId)
                    ? $"zettel:turn:{turnId.Trim()}"
                    : $"zettel:feedback:{cleanDomain}:{cleanAction}";
                if (score >= 0)
                {
                    _ = await resonance.Observe(
                        new KnotObservation(
                            PrimaryKnotId: targetKnot,
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: $"feedback/{cleanDomain}",
                            TiedKnotIds: [$"domain:{cleanDomain}", $"action:{cleanAction}"],
                            OutcomeScore: (float)Math.Clamp(score, 0.1, 1.3),
                            Summary: $"MCP feedback +{score:0.0}: {cleanAction} ({cleanDomain})"),
                        cancellationToken)
                        .WaitAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    _ = await resonance.Inhibit(
                        new KnotInhibition(
                            TriggerKnotId: $"ctx:mcp-reject:{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                            RetiredKnotIds: [targetKnot, $"action:{cleanAction}"],
                            Weight: -1.0f,
                            Reason: $"MCP feedback {score:0.0}: {cleanAction} ({cleanDomain})"),
                        cancellationToken)
                        .WaitAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "Optional Graph B feedback propagation skipped during {Tool}.", toolName);
            }

            return McpToolResults.Json(result, KernelMcpJsonContext.Default.DecisionOutcomeResult);
        }, _logger);

    private static CurriculumEpisode[] FilterEpisodes(
        CurriculumEpisode[] episodes,
        string? domain,
        CurriculumSplit? splitFilter)
    {
        var trimmedDomain = string.IsNullOrWhiteSpace(domain) ? null : domain.Trim();
        var result = new List<CurriculumEpisode>(episodes.Length);
        foreach (var episode in episodes)
        {
            if (episode is null)
            {
                continue;
            }

            if (splitFilter is { } requiredSplit && episode.Split != requiredSplit)
            {
                continue;
            }

            if (trimmedDomain is not null && !string.Equals(episode.Domain, trimmedDomain, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(episode);
        }

        return [.. result];
    }
}
