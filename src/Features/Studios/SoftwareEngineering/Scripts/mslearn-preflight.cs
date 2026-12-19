using System;
using System.Linq;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;

// 0-token procedural ISkill circuit: inspects codebase/task SDKs (<1ms) and prefetches official docs via IDocumentationEntity.
await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
{
    var stimulus = ev.Signal;
    if (!string.Equals(stimulus.Domain, "swe.preflight", StringComparison.OrdinalIgnoreCase)
        && !string.Equals(stimulus.Domain, "code.preflight", StringComparison.OrdinalIgnoreCase))
    {
        continue;
    }

    var prompt = stimulus.ContextText?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(prompt))
    {
        continue;
    }

    var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync("/work", prompt, ct);
    var sdks = perception.DetectedSdks ?? [];
    var gate = Brain.Get<IDecisionGate>();
    var gateDecision = await gate.EvaluateAsync(
        new DecisionStimulus(
            Domain: "swe.preflight",
            ContextText: prompt,
            CandidateActions: ["mslearn-lookup", "skip-docs"],
            FeatureVector: perception.Vector,
            VectorRepresentation: perception.Representation),
        ct);

    var needsDocs = !gateDecision.Abstained
        ? string.Equals(gateDecision.ChosenAction, "mslearn-lookup", StringComparison.Ordinal)
        : sdks.Length > 0 || prompt.Contains("orleans", StringComparison.OrdinalIgnoreCase) || prompt.Contains("aspire", StringComparison.OrdinalIgnoreCase) || prompt.Contains("aot", StringComparison.OrdinalIgnoreCase);

    if (!needsDocs)
    {
        await gate.RecordOutcomeAsync(new DecisionOutcome("swe.preflight", prompt, "skip-docs", 1.0, perception.Vector, perception.Representation), ct);
        continue;
    }

    var docQuery = sdks.Length > 0 ? $"{string.Join(" ", sdks)} {prompt}" : prompt;
    if (docQuery.Length > 160) { docQuery = docQuery[..160]; }
    var hits = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(docQuery, maxResults: 3, ct);
    var urls = hits.Select(static h => h.Url).Where(static u => !string.IsNullOrWhiteSpace(u)).Distinct(StringComparer.Ordinal).ToArray();

    await Brain.Get<IResonanceField>().Observe(
        new KnotObservation(
            PrimaryKnotId: $"zettel:mslearn-preflight:{Math.Abs(prompt.GetHashCode()):x8}",
            Modality: KnotModality.StablePattern,
            ContentCasSha256: null,
            EnvironmentAnchor: "swe/mslearn-preflight",
            TiedKnotIds: [.. sdks.Select(static s => $"sdk:{s}"), .. urls.Select(static u => $"doc:{u}")],
            OutcomeScore: 1.0f,
            Summary: hits.Length > 0 ? $"Official docs preflight ({hits[0].Title}): {hits[0].Snippet}" : "Official docs preflight completed."),
        ct);

    await gate.RecordOutcomeAsync(new DecisionOutcome("swe.preflight", prompt, "mslearn-lookup", hits.Length > 0 ? 1.0 : 0.6, perception.Vector, perception.Representation), ct);
    await Brain.Publish(new DecisionMade("swe.preflight", "mslearn-lookup", 1.0, "is-skill:mslearn-preflight", perception.ElapsedMs), ct);
}
