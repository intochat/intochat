using System;
using System.Linq;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.SoftwareEngineering.Contracts;

// 0-token procedural ISkill circuit: pre-turn architecture plan gate validating scope fan-out and owned-path readiness.
await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
{
    var stimulus = ev.Signal;
    if (!string.Equals(stimulus.Domain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(stimulus.Domain, "swe.plan-gate", StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    var prompt = stimulus.ContextText?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(prompt))
    {
        continue;
    }

    var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync("/work", prompt, ct);
    var gate = Brain.Get<IDecisionGate>();
    var decision = await gate.EvaluateAsync(
        new DecisionStimulus(
            Domain: "swe.architecture-gate",
            ContextText: prompt,
            CandidateActions: ["instant-edit", "architect-plan-required"],
            FeatureVector: perception.Vector,
            VectorRepresentation: perception.Representation),
        ct);

    var hasExplicitPlan = prompt.Contains("OwnedPaths", StringComparison.OrdinalIgnoreCase)
        || prompt.Contains("5-Pillar", StringComparison.OrdinalIgnoreCase)
        || prompt.Contains("architecture-plan-verified", StringComparison.OrdinalIgnoreCase);

    var action = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
        ? decision.ChosenAction!
        : (perception.EstimatedFileFanOut <= 2 || hasExplicitPlan ? "instant-edit" : "architect-plan-required");

    await gate.RecordOutcomeAsync(
        new DecisionOutcome("swe.architecture-gate", prompt, action, 1.0, perception.Vector, perception.Representation),
        ct);

    await Brain.Get<IResonanceField>().Observe(
        new KnotObservation(
            PrimaryKnotId: $"zettel:arch-gate:{Math.Abs(prompt.GetHashCode()):x8}",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: null,
            EnvironmentAnchor: "swe/architecture-plan-gate",
            TiedKnotIds: [$"gate:{action}", $"fanout:{perception.EstimatedFileFanOut}"],
            OutcomeScore: 1.0f,
            Summary: $"Architecture plan gate -> {action} (fanout={perception.EstimatedFileFanOut}, sdks={string.Join(",", perception.DetectedSdks ?? [])})"),
        ct);

    if (string.Equals(action, "architect-plan-required", StringComparison.Ordinal) && !hasExplicitPlan)
    {
        await Brain.Publish(
            new StoryRefinementRequested(
                LinearIssueId: $"plan-{Math.Abs(prompt.GetHashCode()):x6}",
                DevBoxId: SweExperienceDefaults.DefaultDevBoxKey,
                Goal: prompt),
            ct);
    }
    else
    {
        await Brain.Publish(
            new DecisionMade("swe.architecture-gate", action, decision.Abstained ? 1.0 : decision.Confidence, "is-skill:architecture-plan-gate", perception.ElapsedMs),
            ct);
    }
}
