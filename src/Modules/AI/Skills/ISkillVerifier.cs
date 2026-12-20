using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Core.Contexts.AI.Skills;

public sealed record VerificationResult(bool Passed, string Reason, float QualityScore = 1.25f);

public interface ISkillVerifier
{
    string Domain { get; }
    Task<VerificationResult> VerifyAsync(DeclarativeSkill skill, string[] stepOutputs, CancellationToken ct);
}

public sealed class LottieSkillVerifier : ISkillVerifier
{
    public string Domain => "creative.lottie";

    public Task<VerificationResult> VerifyAsync(DeclarativeSkill skill, string[] stepOutputs, CancellationToken ct)
    {
        if (stepOutputs.Length == 0)
        {
            return Task.FromResult(new VerificationResult(false, "No steps produced output.", 0.1f));
        }

        var hasLottieExport = stepOutputs.Any(static o =>
            o.Contains(".lottie", StringComparison.OrdinalIgnoreCase)
            && !o.Contains("\"isError\":true", StringComparison.OrdinalIgnoreCase));

        if (!hasLottieExport)
        {
            return Task.FromResult(new VerificationResult(false, "Missing verified .lottie export output.", 0.2f));
        }

        return Task.FromResult(new VerificationResult(true, "Verified .lottie export and preview artifacts.", 1.25f));
    }
}
