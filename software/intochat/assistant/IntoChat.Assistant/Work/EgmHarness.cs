namespace IntoChat.Assistant.Work;

/// <summary>
/// Deterministic 7-lens Engineering Governance &amp; Mastery (EGM) review harness for orchestrated work runs.
/// </summary>
public sealed class EgmHarness
{
    public const int PassThreshold = 70;

    private readonly TimeProvider _timeProvider;

    public EgmHarness(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public EgmReviewReportDto Evaluate(OrchestrationRunDto run)
    {
        ArgumentNullException.ThrowIfNull(run);

        var lenses = new[]
        {
            ScoreClarity(run),
            ScoreDecomposition(run),
            ScoreDelegation(run),
            ScoreProgress(run),
            ScoreDeterminism(run),
            ScoreObservability(run),
            ScoreSafety(run),
        };

        var overall = (int)Math.Round(lenses.Average(static l => l.Score), MidpointRounding.AwayFromZero);
        var hasFailure = lenses.Any(static l => string.Equals(l.Verdict, "fail", StringComparison.OrdinalIgnoreCase));
        var passed = overall >= PassThreshold && !hasFailure;
        var summary = passed
            ? $"EGM passed ({overall}/100 across 7 lenses) for {DelegationTiers.Name(run.DelegationTier)} run '{run.RunId}'."
            : $"EGM needs attention ({overall}/100 across 7 lenses) for run '{run.RunId}'.";

        return new EgmReviewReportDto(
            RunId: run.RunId,
            OverallScore: overall,
            Passed: passed,
            EvaluatedAtUtc: _timeProvider.GetUtcNow(),
            Lenses: lenses,
            Summary: summary);
    }

    private static EgmLensScoreDto ScoreClarity(OrchestrationRunDto run)
    {
        var len = run.Goal?.Trim().Length ?? 0;
        var score = len switch
        {
            >= 24 => 95,
            >= 10 => 80,
            > 0 => 55,
            _ => 20,
        };
        return Build("clarity", score, len >= 10 ? "Goal is explicit and actionable." : "Goal is too terse or empty.");
    }

    private static EgmLensScoreDto ScoreDecomposition(OrchestrationRunDto run)
    {
        var count = run.Steps?.Length ?? 0;
        var score = count switch
        {
            >= 2 and <= 12 => 95,
            1 => 75,
            > 12 => 70,
            _ => 30,
        };
        return Build("decomposition", score, $"Run has {count} tracked step(s).");
    }

    private static EgmLensScoreDto ScoreDelegation(OrchestrationRunDto run)
    {
        var validTier = run.DelegationTier is >= DelegationTiers.Subagent and <= DelegationTiers.Worker;
        var stepCount = run.Steps?.Length ?? 0;
        var score = !validTier
            ? 40
            : (run.DelegationTier == DelegationTiers.Worker && stepCount < 2)
                ? 75
                : 90;
        return Build("delegation", score, $"Delegated at tier {run.DelegationTier} ({DelegationTiers.Name(run.DelegationTier)}).");
    }

    private static EgmLensScoreDto ScoreProgress(OrchestrationRunDto run)
    {
        if (string.Equals(run.Phase, OrchestrationPhases.Completed, StringComparison.OrdinalIgnoreCase))
        {
            return Build("progress", 100, "Run reached completed phase.");
        }

        if (string.Equals(run.Phase, OrchestrationPhases.Failed, StringComparison.OrdinalIgnoreCase))
        {
            return Build("progress", 35, "Run is in failed phase.");
        }

        if (string.Equals(run.Phase, OrchestrationPhases.Cancelled, StringComparison.OrdinalIgnoreCase))
        {
            return Build("progress", 60, "Run was cancelled.");
        }

        var steps = run.Steps ?? [];
        var done = steps.Count(static s => string.Equals(s.Phase, OrchestrationPhases.Completed, StringComparison.OrdinalIgnoreCase));
        var ratio = steps.Length > 0 ? (int)Math.Round(done * 100.0 / steps.Length) : 0;
        var score = Math.Clamp(65 + (ratio / 3), 65, 95);
        return Build("progress", score, $"Phase '{run.Phase}' with {done}/{steps.Length} step(s) completed.");
    }

    private static EgmLensScoreDto ScoreDeterminism(OrchestrationRunDto run)
    {
        var orderedTimestamps = run.UpdatedAtUtc >= run.CreatedAtUtc;
        var hasRunId = !string.IsNullOrWhiteSpace(run.RunId);
        var score = orderedTimestamps && hasRunId ? 95 : 45;
        return Build("determinism", score, orderedTimestamps && hasRunId
            ? "Run identity and monotonic timestamps are consistent."
            : "Run identity or timestamp ordering is inconsistent.");
    }

    private static EgmLensScoreDto ScoreObservability(OrchestrationRunDto run)
    {
        var hasSummary = !string.IsNullOrWhiteSpace(run.Summary);
        var hasStepOutputs = (run.Steps ?? []).Any(static s => !string.IsNullOrWhiteSpace(s.Output));
        var score = (hasSummary, hasStepOutputs) switch
        {
            (true, true) => 95,
            (true, false) => 82,
            (false, true) => 75,
            _ => 65,
        };
        return Build("observability", score, hasSummary ? "Run summary is recorded." : "Run summary is not yet populated.");
    }

    private static EgmLensScoreDto ScoreSafety(OrchestrationRunDto run)
    {
        var failedWithoutSummary = string.Equals(run.Phase, OrchestrationPhases.Failed, StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrWhiteSpace(run.Summary);
        var score = failedWithoutSummary ? 40 : 95;
        return Build("safety", score, failedWithoutSummary
            ? "Failed run lacks diagnostic summary."
            : "No unsafe or unexplained terminal state detected.");
    }

    private static EgmLensScoreDto Build(string lens, int score, string finding)
    {
        var clamped = Math.Clamp(score, 0, 100);
        var verdict = clamped >= 75 ? "pass" : clamped >= 55 ? "warn" : "fail";
        return new EgmLensScoreDto(lens, clamped, verdict, finding);
    }
}
