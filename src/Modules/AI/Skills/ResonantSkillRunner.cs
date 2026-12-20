using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Core.Contexts.AI.Skills;

public sealed record SkillRunOutcome(
    bool Succeeded,
    string Archetype,
    string Summary,
    float QualityScore,
    string[] StepOutputs,
    string? WorkId = null);

public sealed class ResonantSkillRunner(
    ISkillCapabilityRegistry capabilities,
    IWork? work = null,
    IEnumerable<ISkillVerifier>? verifiers = null,
    IResonanceField? resonance = null,
    IDecisionGate? gate = null)
{
    private readonly ISkillCapabilityRegistry _capabilities = capabilities ?? throw new ArgumentNullException(nameof(capabilities));
    private readonly IWork? _work = work;
    private readonly IReadOnlyList<ISkillVerifier> _verifiers = verifiers is null ? [] : [.. verifiers];
    private readonly IResonanceField? _resonance = resonance;
    private readonly IDecisionGate? _gate = gate;

    public async Task<SkillRunOutcome> RunAsync(
        DeclarativeSkill skill,
        SkillPatch? userOverlay,
        string brief,
        CancellationToken ct,
        string conversationKey = "main")
    {
        ArgumentNullException.ThrowIfNull(skill);
        var effective = SkillRebaseEngine.Resolve(skill, userOverlay);
        var archetype = await SelectArchetypeAsync(effective, brief, ct);
        var totalSteps = effective.Steps.Length + 1;
        WorkSnapshot? run = null;
        if (_work is not null)
        {
            run = await _work.Begin(
                effective.SkillId,
                $"{archetype}:{Guid.NewGuid():N}",
                effective.Title,
                totalSteps,
                string.IsNullOrWhiteSpace(conversationKey) ? "main" : conversationKey.Trim(),
                ct);
        }

        var outputs = new List<string>(effective.Steps.Length);
        for (var i = 0; i < effective.Steps.Length; i++)
        {
            var step = effective.Steps[i];
            var result = await _capabilities.InvokeAsync(step.Op, step.ArgsJson, ct);
            if (!result.Ok)
            {
                var errorSummary = string.IsNullOrWhiteSpace(result.Error)
                    ? $"Step '{step.Id}' ({step.Op}) failed."
                    : result.Error;
                if (_work is not null && run is not null)
                {
                    await _work.Fail(run.WorkId, errorSummary, ct);
                }

                await ObserveAsync(
                    $"skill:{effective.SkillId}:fail:{step.Id}",
                    KnotModality.ToolBinding,
                    effective.Domain,
                    [$"skill:{effective.SkillId}", $"archetype:{archetype}", $"op:{step.Op}"],
                    -1.0f,
                    errorSummary,
                    ct);
                return new SkillRunOutcome(false, archetype, errorSummary, 0f, [.. outputs], run?.WorkId);
            }

            outputs.Add(result.Output);
            if (_work is not null && run is not null)
            {
                await _work.Advance(run.WorkId, i + 1, i + 1, ct);
            }
        }

        var verifier = _verifiers.FirstOrDefault(v => string.Equals(v.Domain, effective.Domain, StringComparison.OrdinalIgnoreCase));
        var qa = verifier is null
            ? new VerificationResult(true, "Completed all steps.")
            : await verifier.VerifyAsync(effective, [.. outputs], ct);

        if (!qa.Passed)
        {
            if (_work is not null && run is not null)
            {
                await _work.Fail(run.WorkId, $"Verification failed: {qa.Reason}", ct);
            }

            await ObserveAsync(
                $"skill:{effective.SkillId}:verify-fail:{archetype}",
                KnotModality.ToolBinding,
                effective.Domain,
                [$"skill:{effective.SkillId}", $"archetype:{archetype}", "op:verify"],
                -0.8f,
                qa.Reason,
                ct);
            return new SkillRunOutcome(false, archetype, qa.Reason, qa.QualityScore, [.. outputs], run?.WorkId);
        }

        if (_work is not null && run is not null)
        {
            await _work.Advance(run.WorkId, totalSteps, totalSteps, ct);
            await _work.Complete(run.WorkId, ct);
        }

        var summary = $"{effective.Title} ({archetype}) verified: {qa.Reason}";
        await ObserveAsync(
            $"skill:{effective.SkillId}:ok:{archetype}",
            KnotModality.StablePattern,
            effective.Domain,
            [$"skill:{effective.SkillId}", $"archetype:{archetype}"],
            qa.QualityScore,
            summary,
            ct);
        return new SkillRunOutcome(true, archetype, summary, qa.QualityScore, [.. outputs], run?.WorkId);
    }

    private async Task<string> SelectArchetypeAsync(DeclarativeSkill skill, string brief, CancellationToken ct)
    {
        if (_gate is null || skill.Archetypes.Length == 0 || string.IsNullOrWhiteSpace(brief))
        {
            return skill.DefaultArchetype;
        }

        var decision = await _gate.EvaluateAsync(
            new DecisionStimulus(skill.Domain, brief, skill.Archetypes),
            ct);
        return !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
            ? decision.ChosenAction!
            : skill.DefaultArchetype;
    }

    private async Task ObserveAsync(
        string primaryKnotId,
        KnotModality modality,
        string environmentAnchor,
        string[] tiedKnotIds,
        float outcomeScore,
        string summary,
        CancellationToken ct)
    {
        if (_resonance is null)
        {
            return;
        }

        await _resonance.Observe(
            new KnotObservation(
                PrimaryKnotId: primaryKnotId,
                Modality: modality,
                ContentCasSha256: null,
                EnvironmentAnchor: environmentAnchor,
                TiedKnotIds: tiedKnotIds,
                OutcomeScore: outcomeScore,
                Summary: summary),
            ct);
    }
}
