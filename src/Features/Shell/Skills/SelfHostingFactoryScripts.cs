namespace IntoChat.OS.Apps.Skills;

internal static class SelfHostingFactoryScripts
{
    public static ExperienceBehaviorScript[] BuildAll() =>
    [
        new(SelfHostingFactorySkill.ResearchScriptId, ResearchScript(), string.Empty),
        new(SelfHostingFactorySkill.ImplementerScriptId, ImplementerScript(), string.Empty),
        new(SelfHostingFactorySkill.GuardianScriptId, SelfHostingFactoryGateScripts.GuardianScript(), string.Empty),
        new(SelfHostingFactorySkill.VerifierScriptId, SelfHostingFactoryGateScripts.VerifierScript(), string.Empty),
    ];

    private static string ResearchScript() => string.Join('\n', ResearchHeader(), ResearchBody());

    private static string ResearchHeader() => """
        using System;
        using DigitalBrain;
        using DigitalBrain.Graph;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Entities;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Flutter.Conversations;
        using IntoChat.OS.Modules.Microsoft.Roslyn;

        await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
        {
            var req = ev.Signal;
            var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
            if (target is not ("self-hosting" or "swe-factory" or "intochat/self-hosting-factory")) { continue; }
            var goal = string.IsNullOrWhiteSpace(req.Text) ? "Audit and verify IntoChat module" : req.Text.Trim();
            var convKey = req.Id.Value;
            var orch = Brain.Get<IMissionOrchestrator>();
        """;

    private static string ResearchBody() => """
            var prep = await Brain.Get<IResonanceField>().PrepareTurn(goal, convKey, "chat", null, ct);
            var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus("intochat/senior-csharp-ddd-architect", goal, ["architect-plan-required", "instant-edit", "parallel-orchestrated-slots"]), ct);
            var route = string.IsNullOrWhiteSpace(gate.ChosenAction) ? "architect-plan-required" : gate.ChosenAction;
            var docs = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(goal, 3, ct);
            try { _ = await Brain.Get<ICodeGraph>().SearchSymbols("default", goal, 8, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
            var slotCount = route == "parallel-orchestrated-slots" ? 2 : 1;
            var stages = new System.Collections.Generic.List<MissionStageSpec>
            {
                new("stage:1:research", $"Stage 1 Research: {goal}", "swe.researcher", goal, []),
            };
            var implIds = new string[slotCount];
            for (var i = 0; i < slotCount; i++)
            {
                var sid = $"stage:2:implement:{i}";
                implIds[i] = sid;
                stages.Add(new(sid, $"Stage 2 Implement Slot {i + 1}: {goal}", "swe.implementer", goal, ["stage:1:research"], WorkspaceIsolation.IsolatedWorktree));
            }
            stages.Add(new("stage:3:guardian", $"Stage 3 Guardian: {goal}", "swe.guardian", goal, implIds, WorkspaceIsolation.None, VerificationPolicy.BuildAndDiagnostics));
            stages.Add(new("stage:4:aspire-verify", $"Stage 4 Aspire Verify: {goal}", "swe.verifier", goal, ["stage:3:guardian"], WorkspaceIsolation.None, VerificationPolicy.AspireOtlpZeroError));
            var mission = await orch.PlanMission(new MissionPlanSpec("swe.factory", $"epic:{req.EntryId.Value}", $"Self-Host Epic: {goal}", convKey, stages.ToArray()), ct);
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:design-grill:{mission.MissionId}", KnotModality.StablePattern, null, "swe.factory", ["knot:ddd", "knot:design-grill", $"route:{route}"], null, 1.15f, $"3-Option DDD Design Grill route={route}; <=250 LOC C#, <=350 LOC Dart, zero comments DB0060, Gemini Neon (Low)."), ct);
            await orch.CompleteStage(mission.MissionId, "stage:1:research", new MissionStageOutcome($"Research complete (route={route}, docs={docs.Length})"), ct);
            await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply("ino", $"Stage 1 done (mission={mission.MissionId}, route={route}, slots={implIds.Length}, docs={docs.Length}, tools={prep.PreferredTools.Length}).", ct: ct);
        }
        """;

    private static string ImplementerScript() => """
        using System;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Agents;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<MissionStageReady>(ct: ct))
        {
            var s = ev.Signal;
            if (!s.StageId.StartsWith("stage:2:implement", StringComparison.Ordinal)) { continue; }
            var orch = Brain.Get<IMissionOrchestrator>();
            await orch.StartStage(s.MissionId, s.StageId, ct);
            var wb = Brain.Get<IInoWorkbench>();
            var slot = await wb.PrepareWorktree($"{s.MissionId}-{s.StageId}", null, null, ct);
            var lease = new WorkspaceLease(slot.WorktreeId, slot.BranchName, MergeOnSuccess: true, CleanupOnTerminal: true);
            await orch.AttachWorkspaceLease(s.MissionId, s.StageId, lease, ct);
            var step = await Brain.Get<IAgentRuntime>().ExecuteBoundedStepAsync(new AgentAskRequest($"[Self-Hosting Stage 2 Slot '{slot.WorktreeId}' on branch '{slot.BranchName}'] Implement <=250 LOC C# / <=350 LOC Dart, 0 comments: {s.Title}", Instructions: $"Execute changes strictly inside worktreeId='{slot.WorktreeId}'.", SpecialistHandle: "swe-implementer", Contracts: ["ino.workbench", "roslyn.codegraph"], Model: "gemini-4-neon-low", MaxSteps: 8), $"{s.MissionId}:{s.StageId}:a{s.Attempt}", ct);
            if (string.IsNullOrWhiteSpace(step.Answer)) { await orch.FailStage(s.MissionId, s.StageId, "Implementer step returned empty output.", ct); continue; }
            await orch.CompleteStage(s.MissionId, s.StageId, new MissionStageOutcome($"Implemented on {slot.BranchName}: {(step.Answer.Length <= 240 ? step.Answer : step.Answer[..240])}", Lease: lease), ct);
        }
        """;
}
