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
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<MissionStageReady>(ct: ct))
        {
            var s = ev.Signal;
            if (s.StageId != "stage:3:guardian") { continue; }
            var orch = Brain.Get<IMissionOrchestrator>();
            var mission = await orch.StartStage(s.MissionId, s.StageId, ct);
            var wb = Brain.Get<IInoWorkbench>();
            var activeWorktreeId = mission.ActiveLeases.LastOrDefault(static l => !l.Cleaned)?.WorktreeId;
            var diags = await wb.RoslynDiagnostics(null, null, activeWorktreeId, 60, ct);
            var errors = diags.Count(d => d.Severity == "Error" || d.Id is "DB0060" or "DB0061" or "DB0062");
        """;

    private static string GuardianBody() => """
            var netLoc = 0;
            if (!string.IsNullOrWhiteSpace(activeWorktreeId))
            {
                var diff = await wb.RunCommand("git", ["diff", "--numstat", "HEAD~1..HEAD"], null, activeWorktreeId, 20, ct);
                foreach (var line in (diff.Stdout ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split('\t');
                    if (p.Length >= 2 && int.TryParse(p[0], out var a) && int.TryParse(p[1], out var r)) { netLoc += a - r; }
                }
            }
            if (errors > 0)
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:guardian-block:{s.MissionId}", ["zettel:swe-stage3-guardian-pre-merge-gate"], -1.0f, $"Guardian blocked (errors={errors}, netLoc={netLoc})"), ct);
                await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/codebase-guardian", s.Title, "reject-guardian-gate", -1.0), ct);
                await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(s.MissionId, CurriculumSplit.Train, false, 1, -1.0, false, false, false), ct);
                await orch.FailStage(s.MissionId, s.StageId, $"Guardian pre-merge gate blocked ({errors} diagnostics).", ct);
                continue;
            }
            await orch.CompleteStage(s.MissionId, s.StageId, new MissionStageOutcome($"Guardian clean (netLoc={netLoc})", new VerificationReceipt(true, "guardian", "0 Roslyn/DB violations", 0)), ct);
        }
        """;

    private static string VerifierHeader() => """
        using System;
        using DigitalBrain;
        using DigitalBrain.Graph;
        using IntoChat.Aspire;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;

        await foreach (var ev in Brain.On<MissionStageReady>(ct: ct))
        {
            var s = ev.Signal;
            if (s.StageId != "stage:4:aspire-verify") { continue; }
            var orch = Brain.Get<IMissionOrchestrator>();
            await orch.StartStage(s.MissionId, s.StageId, ct);
            var aspire = Brain.Get<IAspire>(IAspire.KeyPattern);
            var res = await aspire.Resources();
            var snap = await aspire.TelemetrySnapshot("os", 100);
            var errCount = snap.ErrorLogCount + snap.ErrorSpanCount + (res.Items.Length == 0 ? 1 : 0);
        """;

    private static string VerifierBody() => """
            if (errCount > 0)
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:aspire-fail:{s.MissionId}", ["zettel:swe-stage4-aspire-otlp-zero-error-gate"], -1.0f, $"Aspire OTLP errors={errCount}, resources={res.Items.Length}"), ct);
                await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/aspire-verifier", s.Title, "reject-aspire-gate", -1.0), ct);
                await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(s.MissionId, CurriculumSplit.Train, false, 1, -1.0, false, false, false), ct);
                await orch.FailStage(s.MissionId, s.StageId, $"Aspire OTLP verification failed (errors={errCount}).", ct);
                continue;
            }
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:verified:{s.MissionId}", KnotModality.StablePattern, null, "swe.factory", ["knot:aspire", "knot:verified"], null, 1.25f, $"Aspire OTLP clean ({res.Items.Length} resources): {s.Title}"), ct);
            await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/aspire-verifier", s.Title, "accept-aspire-gate", 1.0), ct);
            await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(s.MissionId, CurriculumSplit.Train, true, 1, 1.0, true, false, false), ct);
            await Brain.Get<IResonanceField>().Consolidate(3, ct);
            await orch.CompleteStage(s.MissionId, s.StageId, new MissionStageOutcome($"Aspire OTLP clean ({res.Items.Length} resources)", new VerificationReceipt(true, "aspire-otlp", "0 OTLP errors", 0)), ct);
        }
        """;
}
