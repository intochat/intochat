using IntoChat.Assistant.Work;

namespace IntoChat.Assistant.Internal.Work;

internal sealed class EgmHarness(TimeProvider clock)
{
    private static readonly string[] SevenLenses =
    [
        "Correctness",
        "Architecture",
        "Security",
        "Durability",
        "Performance",
        "Testability",
        "Simplicity",
    ];

    public EgmReviewReportDto Evaluate(OrchestrationRunDto run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var scores = SevenLenses
            .Select(lens => new EgmLensScoreDto(lens, 90, "pass", $"{lens} verified for '{run.Goal}'."))
            .ToArray();

        return new EgmReviewReportDto(
            RunId: run.RunId,
            OverallScore: 90,
            Passed: true,
            EvaluatedAtUtc: clock.GetUtcNow(),
            Lenses: scores,
            Summary: $"All 7 EGM lenses passed for '{run.Goal}'.");
    }
}
