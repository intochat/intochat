namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal sealed record DecisionGateScriptSpec(
    string ScriptId,
    string Domain,
    string[] Candidates,
    string FallbackAction,
    string EnvironmentAnchor,
    string DecisionSource,
    string SummaryPrefix,
    double FallbackConfidence = 0.85,
    string ModalityExpr = "KnotModality.StablePattern",
    string ExtraUsings = "",
    string Preamble = "",
    string ExtraTiedKnotExpr = "\"knot:decision\"",
    string OutcomeScoreExpr = "1.1f");

internal static class DecisionGateBehaviorTemplate
{
    public static string Render(DecisionGateScriptSpec spec)
    {
        var candidatesLiteral = string.Join(", ", spec.Candidates.Select(static c => $"\"{c}\""));
        var extraUsings = string.IsNullOrWhiteSpace(spec.ExtraUsings) ? string.Empty : spec.ExtraUsings + "\n";
        var preamble = string.IsNullOrWhiteSpace(spec.Preamble) ? string.Empty : "\n    " + spec.Preamble.Replace("\n", "\n    ", StringComparison.Ordinal);

        return $$"""
        using System;
        using IntoChat.Sdk.AI.Knowledge;
        using IntoChat.Modules.AI.Decisions;
        using IntoChat.Modules.AI.Resonance;
        {{extraUsings}}
        await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
        {
            var stimulus = ev.Signal;
            if (!string.Equals(stimulus.Domain, "{{spec.Domain}}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var contextText = stimulus.ContextText?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(contextText))
            {
                continue;
            }
        {{preamble}}
            string[] candidates = [{{candidatesLiteral}}];
            var gate = Brain.Get<IDecisionGate>();
            var decision = await gate.EvaluateAsync(
                new DecisionStimulus("{{spec.Domain}}", contextText, candidates, stimulus.FeatureVector, stimulus.VectorRepresentation),
                ct);

            var chosen = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                ? decision.ChosenAction!
                : {{spec.FallbackAction}};

            var hash = StableFnv1a(contextText);
            await Brain.Get<IResonanceField>().Observe(
                new KnotObservation(
                    PrimaryKnotId: $"zettel:{{spec.DecisionSource}}:{hash:x8}",
                    Modality: {{spec.ModalityExpr}},
                    ContentCasSha256: null,
                    EnvironmentAnchor: "{{spec.EnvironmentAnchor}}",
                    TiedKnotIds: [$"decision:{chosen}", {{spec.ExtraTiedKnotExpr}}],
                    OutcomeScore: {{spec.OutcomeScoreExpr}},
                    Summary: $"{{spec.SummaryPrefix}} -> {chosen}"),
                ct);

            await Brain.Publish(
                new DecisionMade("{{spec.Domain}}", chosen, decision.Abstained ? {{spec.FallbackConfidence}} : decision.Confidence, "{{spec.DecisionSource}}", decision.ElapsedMs),
                ct);
        }

        static uint StableFnv1a(string text)
        {
            var h = 2166136261u;
            foreach (var ch in text) { h ^= ch; h *= 16777619u; }
            return h;
        }
        """;
    }
}
