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
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Entities;
        using IntoChat.OS.Modules.AI.Memory;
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
            var work = Brain.Get<IWork>();
            var root = await work.Begin("swe.factory", $"epic:{req.EntryId.Value}", $"Self-Host Epic: {goal}", 4, convKey, ct);
            var owner = $"swarm:{root.WorkId}";
            var w1 = await work.Begin(owner, "stage:1:research", $"Stage 1 Research: {goal}", 4, convKey, ct);
        """;

    private static string ResearchBody() => """
            var prep = await Brain.Get<IResonanceField>().PrepareTurn(goal, convKey, "chat", null, ct);
            var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus("intochat/senior-csharp-ddd-architect", goal, ["architect-plan-required", "instant-edit", "parallel-orchestrated-slots"]), ct);
            var route = string.IsNullOrWhiteSpace(gate.SelectedAction) ? "architect-plan-required" : gate.SelectedAction;
            await work.Advance(w1.WorkId, 1, 1, ct);
            var docs = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(goal, 3, ct);
            await work.Advance(w1.WorkId, 2, 2, ct);
            _ = await Brain.Get<ICodeGraph>().SearchSymbols("default", goal, 8, ct);
            await work.Advance(w1.WorkId, 3, 3, ct);
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:design-grill:{root.WorkId}", $"3-Option DDD Design Grill route={route}; 50%-ceremony-reduction <=250 LOC C#, <=350 LOC Dart, zero comments DB0060, 0 material.dart, Gemini Neon (Low).", KnotModality.StablePattern, "swe.factory", ["knot:ddd", "knot:design-grill", $"route:{route}"], 1.15f), ct);
            var parallel = route == "parallel-orchestrated-slots" || goal.Contains("parallel", StringComparison.OrdinalIgnoreCase);
            string[] implIds;
            if (parallel)
            {
                var w2a = await work.Begin(owner, "stage:2:implement:slot-a", $"Stage 2 Slot A: {goal}", 2, convKey, ct);
                var w2b = await work.Begin(owner, "stage:2:implement:slot-b", $"Stage 2 Slot B: {goal}", 2, convKey, ct);
                await work.Block(w2a.WorkId, new WorkBlockReason.DependencyBlock([w1.WorkId]), 0, ct);
                await work.Block(w2b.WorkId, new WorkBlockReason.DependencyBlock([w1.WorkId]), 0, ct);
                implIds = [w2a.WorkId, w2b.WorkId];
            }
            else
            {
                var w2 = await work.Begin(owner, "stage:2:implement", $"Stage 2 Slot Implement: {goal}", 2, convKey, ct);
                await work.Block(w2.WorkId, new WorkBlockReason.DependencyBlock([w1.WorkId]), 0, ct);
                implIds = [w2.WorkId];
            }
            var w3 = await work.Begin(owner, "stage:3:guardian", $"Stage 3 Guardian Review: {goal}", 2, convKey, ct);
            await work.Block(w3.WorkId, new WorkBlockReason.DependencyBlock(implIds), 0, ct);
            var w4 = await work.Begin(owner, "stage:4:aspire-verify", $"Stage 4 Aspire OTLP Verify: {goal}", 2, convKey, ct);
            await work.Block(w4.WorkId, new WorkBlockReason.DependencyBlock([w3.WorkId]), 0, ct);
            await work.Advance(w1.WorkId, 4, 4, ct);
            await work.Complete(w1.WorkId, ct);
            await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply("ino", $"Stage 1 done (route={route}, slots={implIds.Length}, docs={docs.Length}, resonance={prep.PromptBlock.Length}).", ct);
        }
        """;

    private static string ImplementerScript() => """
        using System;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.DevBox;
        using IntoChat.OS.Modules.Flutter.Conversations;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (c.Status != WorkStatus.Active || !c.Key.StartsWith("stage:2:implement", StringComparison.Ordinal)) { continue; }
            var work = Brain.Get<IWork>();
            var slot = await Brain.Get<IInoWorkbench>().PrepareWorktree(c.WorkId, ct);
            await work.Advance(c.WorkId, 1, 1, ct);
            if (!string.IsNullOrWhiteSpace(c.ConversationId))
            {
                await Brain.Get<IConversation>(IConversation.KeyOf(new ConversationId(c.ConversationId))).PostReply(
                    "ino",
                    $"@Ino [ModelId: gemini-4-neon-low] Slot {slot.WorktreeId} ({slot.BranchName}) ready for {c.Title}. Follow 3-Option DDD Design Grill, zero comments (DB0060), <=250 LOC C#, <=350 LOC Dart (mix+naked_ui), and avoid synchronous CLI builds inside grain turns.",
                    ct);
            }
            await work.Advance(c.WorkId, 2, 2, ct);
            await work.Complete(c.WorkId, ct);
        }
        """;
}
