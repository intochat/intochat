using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

public static class DisciplinedExecutorSkill
{
    public const string SkillId = "intochat/disciplined-executor";
    public const string StageRunnerScriptId = "executor/stage-runner";

    private static readonly Lazy<SkillBundle> Cached = new(Build);
    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build() => ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
        SkillId,
        "Disciplined Executor",
        "Executes ready IMissionOrchestrator stages inside fresh capability-scoped Gemini Neon (Low) subagent turns with UpstreamSummaries handoff, isolated worktrees, heartbeat renewal, and bounded Roslyn repair.",
        "terminal",
        "Orchestration",
        ["ai.orchestration", "ai.runtime", "ai.resonance", "ino.workbench", "roslyn.codegraph"],
        [],
        BuildZettels(),
        [new(StageRunnerScriptId, StageRunnerScript(), string.Empty)],
        BuildFeatures(),
        0.95,
        0.48,
        0.91));

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:executor-fresh-context-subagent", "Run every MissionStageReady inside a fresh-context IAgentRuntime.ExecuteBoundedStepAsync subagent on gemini-4-neon-low seeded only with Objective, OwnedPaths, and UpstreamSummaries.", KnotModality.StablePattern, "skill:intochat/disciplined-executor", ["knot:subagent", "knot:fresh-context", "knot:gemini-neon-low", "contract:ai.runtime"], 1.28f),
        new("zettel:executor-bounded-roslyn-repair", "Verify isolated worktree edits via IInoWorkbench.RoslynDiagnostics with up to 2 bounded repair steps before calling CompleteStage; record -1.0f inhibition on unrecoverable failure.", KnotModality.StablePattern, "skill:intochat/disciplined-executor", ["knot:roslyn-repair", "knot:heartbeat", "knot:worktree", "contract:ino.workbench"], 1.27f),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("executor/disciplined-executor.feature", """
            Feature: Fresh-Context Subagent Stage Execution & Bounded Repair
              As an IntoChat OS mission orchestrator
              I want ready stages executed by fresh-context Gemini Neon (Low) subagents with heartbeat renewal and Roslyn repair
              So that long-running missions stay within context budgets and self-heal compiler diagnostics

              Scenario: Executor runs ready stage with bounded subagent and completes stage
                Given a MissionStageReady signal arrives for specialist "disciplined-executor"
                When DisciplinedExecutorSkill starts the stage and invokes IAgentRuntime.ExecuteBoundedStepAsync
                Then heartbeat is renewed and IMissionOrchestrator.CompleteStage records the concise stage summary
            """),
    ];

    private static string StageRunnerScript() => string.Join('\n', RunnerHeader(), RunnerBody());

    private static string RunnerHeader() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Agents;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<MissionStageReady>(ct: ct))
        {
            var s = ev.Signal;
            var spec = (s.SpecialistId ?? string.Empty).Trim().ToLowerInvariant();
            if (spec is not ("disciplined-executor" or "executor" or "swe.developer")) { continue; }
            var orch = Brain.Get<IMissionOrchestrator>();
            var wb = Brain.Get<IInoWorkbench>();
            var runtime = Brain.Get<IAgentRuntime>();
            MissionSnapshot snap;
            try { snap = await orch.StartStage(s.MissionId, s.StageId, ct); }
            catch (InvalidOperationException) { continue; }
            var stageSnap = snap.Stages.FirstOrDefault(x => string.Equals(x.StageId, s.StageId, StringComparison.Ordinal));
            if (stageSnap is null) { continue; }
            WorkspaceLease? lease = stageSnap.Lease;
            if (stageSnap.Isolation == WorkspaceIsolation.IsolatedWorktree && (lease is null || lease.Cleaned))
            {
                var wt = await wb.PrepareWorktree($"{s.MissionId}-{s.StageId}-a{s.Attempt}", null, null, ct);
                lease = new WorkspaceLease(wt.WorktreeId, wt.BranchName, MergeOnSuccess: true, CleanupOnTerminal: true);
                await orch.AttachWorkspaceLease(s.MissionId, s.StageId, lease, ct);
            }
        """;

    private static string RunnerBody() => """
            var upstream = s.UpstreamSummaries is { Length: > 0 } ? string.Join("\n- ", s.UpstreamSummaries) : "none";
            var owned = s.OwnedPaths is { Length: > 0 } ? string.Join(", ", s.OwnedPaths) : "*";
            var wtInfo = lease is not null ? $"Isolated WorktreeId='{lease.WorktreeId}' (branch '{lease.BranchName}'). Pass worktreeId='{lease.WorktreeId}' on any write/replace/command tool." : "Read-only / non-worktree stage.";
            string[] contracts = lease is not null ? ["ino.workbench", "roslyn.codegraph"] : ["roslyn.codegraph"];
            await orch.RenewStageHeartbeat(s.MissionId, s.StageId, $"attempt-{s.Attempt}:subagent", ct);
            try
            {
                var step = await runtime.ExecuteBoundedStepAsync(new AgentAskRequest(
                    Prompt: $"Mission: {s.MissionId}\nStage: {s.StageId} ({s.Title})\nAttempt: {s.Attempt}\nObjective: {s.Objective}\nOwnedPaths: {owned}\n{wtInfo}\nUpstream Handoffs:\n- {upstream}",
                    Instructions: "Execute this bounded stage concisely within OwnedPaths. Respect <=250 LOC per C# file, <=350 LOC per Dart file, zero comments (DB0060), and Native AOT safety. Return a concise factual summary of findings or edits.",
                    SpecialistHandle: "disciplined-executor",
                    Contracts: contracts,
                    Model: "gemini-4-neon-low",
                    MaxSteps: 8), $"{s.MissionId}:{s.StageId}:a{s.Attempt}", ct);
                var summary = string.IsNullOrWhiteSpace(step.Answer) ? $"Completed {s.Title}" : step.Answer.Trim();
                string[]? artifacts = step.ToolsCalled;
                if (lease is not null)
                {
                    for (var repair = 1; repair <= 2; repair++)
                    {
                        await orch.RenewStageHeartbeat(s.MissionId, s.StageId, $"repair-check-{repair}", ct);
                        var diags = await wb.RoslynDiagnostics(null, null, lease.WorktreeId, 40, ct);
                        var errs = diags.Where(static d => d.Severity == "Error" || d.Id is "DB0050" or "DB0060" or "DB0061").ToArray();
                        if (errs.Length == 0) { break; }
                        var diagText = string.Join("\n", errs.Take(10).Select(static d => $"{d.RelativePath}({d.Line}): {d.Id}: {d.Message}"));
                        var fix = await runtime.ExecuteBoundedStepAsync(new AgentAskRequest(
                            Prompt: $"WorktreeId='{lease.WorktreeId}' has {errs.Length} Roslyn/analyzer errors within OwnedPaths ({owned}):\n{diagText}\nFix them now.",
                            Instructions: "Repair the reported C# diagnostics inside the worktree without exceeding 250 LOC or adding comments.",
                            SpecialistHandle: "disciplined-executor",
                            Contracts: ["ino.workbench"],
                            Model: "gemini-4-neon-low",
                            MaxSteps: 6), $"{s.MissionId}:{s.StageId}:a{s.Attempt}:fix{repair}", ct);
                        if (!string.IsNullOrWhiteSpace(fix.Answer)) { summary = $"{summary} (repaired round {repair})"; }
                    }
                    var finalDiags = await wb.RoslynDiagnostics(null, null, lease.WorktreeId, 20, ct);
                    var finalErrs = finalDiags.Count(static d => d.Severity == "Error" || d.Id is "DB0050" or "DB0060" or "DB0061");
                    if (finalErrs > 0)
                    {
                        await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:exec-diag-fail:{s.MissionId}:{s.StageId}", ["zettel:executor-bounded-roslyn-repair"], -1.0f, $"Stage {s.StageId} left {finalErrs} Roslyn errors after 2 repair attempts."), ct);
                        await orch.FailStage(s.MissionId, s.StageId, $"Stage '{s.StageId}' failed with {finalErrs} unresolved Roslyn diagnostics.", ct);
                        continue;
                    }
                    var commit = await wb.CommitAndPushWorktree(lease.WorktreeId, $"feat({s.StageId}): {s.Title}", pushToRemote: false, ct);
                    if (commit.ChangedFiles is { Length: > 0 }) { artifacts = commit.ChangedFiles; }
                }
                if (summary.Length > 400) { summary = summary[..400]; }
                await orch.CompleteStage(s.MissionId, s.StageId, new MissionStageOutcome(summary, Lease: lease, Artifacts: artifacts), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"zettel:exec-ex:{s.MissionId}:{s.StageId}", ["zettel:executor-fresh-context-subagent"], -1.0f, ex.Message), ct);
                await orch.FailStage(s.MissionId, s.StageId, ex.Message, ct);
            }
        }
        """;
}
