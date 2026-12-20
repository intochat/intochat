namespace IntoChat.OS.Apps.Skills;

internal static class SelfHostingFactoryGateScripts
{
    public static string GuardianScript() => string.Join('\n', GuardianHeader(), GuardianBody());

    public static string VerifierScript() => string.Join('\n', VerifierHeader(), VerifierBody());

    private static string GuardianHeader() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (c.Key != "stage:3:guardian" || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }
            var wb = Brain.Get<IInoWorkbench>();
            var slots = await wb.ListWorktrees(ct);
            var activeSlot = slots.Length > 0 ? slots[^1] : null;
            var diags = await wb.RoslynDiagnostics(null, null, activeSlot?.WorktreeId, 60, ct);
            var bad = diags.Any(d => d.Severity == "Error" || d.Id is "DB0060" or "DB0061" or "DB0062");
        """;

    private static string GuardianBody() => """
            var netLoc = 0;
            if (activeSlot is not null)
            {
                var diff = await wb.RunCommand("git", ["diff", "--numstat", "HEAD~1..HEAD"], null, activeSlot.WorktreeId, 20, ct);
                foreach (var line in (diff.Stdout ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split('\t');
                    if (p.Length >= 2 && int.TryParse(p[0], out var a) && int.TryParse(p[1], out var r)) { netLoc += a - r; }
                }
            }
            if (bad)
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:guardian-block:{c.WorkId}", ["zettel:swe-stage3-guardian-pre-merge-gate"], -1.0f, $"Guardian blocked (netLoc={netLoc})"), ct);
                await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", c.Title, "reject-guardian-gate", -1.0), ct);
                await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(c.WorkId, CurriculumSplit.Train, false, 1, -1.0, false, false, false), ct);
                await Brain.Get<IWork>().Fail(c.WorkId, "Guardian pre-merge gate blocked.", ct);
                continue;
            }
            await Brain.Get<IWork>().Complete(c.WorkId, ct);
        }
        """;

    private static string VerifierHeader() => """
        using System;
        using DigitalBrain;
        using DigitalBrain.Graph;
        using IntoChat.Aspire;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.AI.Resonance;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (c.Key != "stage:4:aspire-verify" || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }
            var aspire = Brain.Get<IAspire>();
            var res = await aspire.Resources();
            var snap = await aspire.TelemetrySnapshot("os", 100);
            var hasErr = snap.ErrorLogCount > 0 || snap.ErrorSpanCount > 0 || res.Items.Length == 0;
        """;

    private static string VerifierBody() => """
            if (hasErr)
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:aspire-fail:{c.WorkId}", ["zettel:swe-stage4-aspire-otlp-zero-error-gate"], -1.0f, $"Aspire OTLP errors={snap.ErrorLogCount + snap.ErrorSpanCount}, resources={res.Items.Length}"), ct);
                await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/aspire-verifier", c.Title, "reject-aspire-gate", -1.0), ct);
                await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(c.WorkId, CurriculumSplit.Train, false, 1, -1.0, false, false, false), ct);
                await Brain.Get<IWork>().Fail(c.WorkId, "Aspire OTLP verification failed.", ct);
                continue;
            }
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:verified:{c.WorkId}", KnotModality.StablePattern, null, "swe.factory", ["knot:aspire", "knot:verified"], null, 1.25f, $"Aspire OTLP clean ({res.Items.Length} resources): {c.Title}"), ct);
            await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/aspire-verifier", c.Title, "accept-aspire-gate", 1.0), ct);
            await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(c.WorkId, CurriculumSplit.Train, true, 1, 1.0, true, false, false), ct);
            await Brain.Get<IResonanceField>().Consolidate(3, ct);
            await Brain.Get<IWork>().Complete(c.WorkId, ct);
        }
        """;
}
