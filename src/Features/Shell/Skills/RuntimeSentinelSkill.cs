using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

public static class RuntimeSentinelSkill
{
    public const string SkillId = "intochat/runtime-sentinel";
    public const string VerifyStageScriptId = "sentinel/verify-stage";
    public const string MissionLearnerScriptId = "sentinel/mission-learner";

    private static readonly Lazy<SkillBundle> Cached = new(Build);
    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build() => ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
        SkillId,
        "Runtime Sentinel",
        "Gates verification stages with live Roslyn + Aspire OTLP zero-error receipts and closes the GI self-improvement loop on terminal MissionChanged signals.",
        "shield-check",
        "Orchestration",
        ["ai.orchestration", "ai.resonance", "ai.decision-gate", "ai.training-gym", "ino.workbench", "aspire", "conversation"],
        [],
        BuildZettels(),
        [
            new(VerifyStageScriptId, VerifyStageScript(), string.Empty),
            new(MissionLearnerScriptId, MissionLearnerScript(), string.Empty),
        ],
        BuildFeatures(),
        0.97,
        0.50,
        0.94));

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:sentinel-aspire-otlp-receipt", "Issue VerificationReceipt(Passed: true, ErrorCount: 0) only after verifying 0 Roslyn errors and 0 live Aspire OTLP error logs/spans via IAspire.TelemetrySnapshot.", KnotModality.StablePattern, "skill:intochat/runtime-sentinel", ["knot:runtime-sentinel", "knot:aspire", "knot:verification-receipt", "contract:aspire"], 1.30f),
        new("zettel:sentinel-terminal-gi-feedback-loop", "On terminal MissionChanged (Succeeded or Failed), record closed-loop outcomes in IDecisionGate, ITrainingGym, and IResonanceField so policy heads and Graph B continuously self-improve.", KnotModality.StablePattern, "skill:intochat/runtime-sentinel", ["knot:self-improvement", "knot:training-gym", "knot:decision-gate", "contract:ai.training-gym"], 1.30f),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("sentinel/runtime-sentinel.feature", """
            Feature: Runtime Sentinel Telemetry Gate & Closed-Loop GI Learning
              As an IntoChat OS supervisor
              I want every mission verified against Roslyn diagnostics and live Aspire OTLP telemetry before completion
              So that regressions are blocked immediately and verified outcomes train Graph B and Venn decision heads

              Scenario: Sentinel verifies ready verification stage and records terminal GI verdict
                Given a MissionStageReady signal arrives for specialist "runtime-sentinel"
                When RuntimeSentinelSkill inspects Roslyn diagnostics and Aspire OTLP telemetry
                Then a zero-error VerificationReceipt completes the mission and records closed-loop GI learning
            """),
    ];

    private static string VerifyStageScript() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.Aspire;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<MissionStageReady>(ct: ct))
        {
            var s = ev.Signal;
            var spec = (s.SpecialistId ?? string.Empty).Trim().ToLowerInvariant();
            if (spec is not ("runtime-sentinel" or "sentinel")) { continue; }
            var orch = Brain.Get<IMissionOrchestrator>();
            MissionSnapshot mission;
            try { mission = await orch.StartStage(s.MissionId, s.StageId, ct); }
            catch (InvalidOperationException) { continue; }
            var stage = mission.Stages.FirstOrDefault(x => string.Equals(x.StageId, s.StageId, StringComparison.Ordinal));
            if (stage is null) { continue; }
            var activeWt = mission.ActiveLeases.LastOrDefault(static l => !l.Cleaned)?.WorktreeId;
            var roslynErrors = 0;
            if (!string.IsNullOrWhiteSpace(activeWt))
            {
                var diags = await Brain.Get<IInoWorkbench>().RoslynDiagnostics(null, null, activeWt, 40, ct);
                roslynErrors = diags.Count(static d => d.Severity == "Error" || d.Id is "DB0050" or "DB0060" or "DB0061");
            }
            var otlpErrors = 0;
            var resourceCount = 0;
            if (stage.Verification == VerificationPolicy.AspireOtlpZeroError)
            {
                var aspire = Brain.Get<IAspire>(IAspire.KeyPattern);
                var res = await aspire.Resources();
                resourceCount = res.Items.Length;
                var snap = await aspire.TelemetrySnapshot("os", 100);
                otlpErrors = snap.ErrorLogCount + snap.ErrorSpanCount;
            }
            var totalErrors = roslynErrors + otlpErrors;
            if (totalErrors > 0)
            {
                await orch.FailStage(s.MissionId, s.StageId, $"Runtime Sentinel blocked mission (roslynErrors={roslynErrors}, otlpErrors={otlpErrors}).", ct);
                continue;
            }
            var summary = $"Verified clean (roslynErrors=0, otlpErrors=0, aspireResources={resourceCount})";
            await orch.CompleteStage(s.MissionId, s.StageId, new MissionStageOutcome(summary, new VerificationReceipt(true, "runtime-sentinel", summary, 0)), ct);
        }
        """;

    private static string MissionLearnerScript() => """
        using System;
        using DigitalBrain;
        using DigitalBrain.Graph;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Flutter.Conversations;

        await foreach (var ev in Brain.On<MissionChanged>(ct: ct))
        {
            var m = ev.Signal;
            if (m.Status is not (MissionStatus.Succeeded or MissionStatus.Failed)) { continue; }
            var passed = m.Status == MissionStatus.Succeeded;
            var score = passed ? 1.0 : -1.0;
            await Brain.Get<IDecisionGate>().RecordOutcomeWithReceiptAsync(new DecisionOutcome("intochat/runtime-sentinel", m.Title, passed ? "mission-verified" : "mission-failed", score), ct);
            await Brain.Get<ITrainingGym>().RecordVerdict(new EpisodeVerdict(m.MissionId, CurriculumSplit.Train, passed, m.TotalStages, 1.0, true, true, passed, m.Error), ct);
            if (passed)
            {
                await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:mission:{m.MissionId}", KnotModality.StablePattern, null, m.Owner, ["knot:mission-verified", $"owner:{m.Owner}"], null, 1.20f, $"Mission '{m.Title}' succeeded ({m.CompletedStages}/{m.TotalStages} stages)."), ct);
                await Brain.Get<IResonanceField>().Consolidate(2, ct);
            }
            else
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:mission-fail:{m.MissionId}", ["zettel:sentinel-aspire-otlp-receipt"], -1.0f, m.Error ?? $"Mission '{m.Title}' failed."), ct);
            }
            if (!string.IsNullOrWhiteSpace(m.ConversationKey) && string.Equals(m.Owner, "mission.planner", StringComparison.OrdinalIgnoreCase))
            {
                var statusText = passed ? $"Mission `{m.MissionId}` verified and completed ({m.CompletedStages}/{m.TotalStages} stages)." : $"Mission `{m.MissionId}` failed: {m.Error}";
                await Brain.Get<IConversation>(m.ConversationKey).PostReply("ino", statusText, ct: ct);
            }
        }
        """;
}
