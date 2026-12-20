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
            var route = string.IsNullOrWhiteSpace(gate.ChosenAction) ? "architect-plan-required" : gate.ChosenAction;
            await work.Advance(w1.WorkId, 1, 1, ct);
            var docs = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(goal, 3, ct);
            await work.Advance(w1.WorkId, 2, 2, ct);
            _ = await Brain.Get<ICodeGraph>().SearchSymbols("default", goal, 8, ct);
            await work.Advance(w1.WorkId, 3, 3, ct);
            await Brain.Get<IResonanceField>().Observe(new KnotObservation($"zettel:design-grill:{root.WorkId}", KnotModality.StablePattern, null, "swe.factory", ["knot:ddd", "knot:design-grill", $"route:{route}"], null, 1.15f, $"3-Option DDD Design Grill route={route}; <=250 LOC C#, <=350 LOC Dart, zero comments DB0060, Gemini Neon (Low)."), ct);
            var slotCount = route == "parallel-orchestrated-slots" ? 2 : 1;
            var implIds = new string[slotCount];
            for (var i = 0; i < slotCount; i++) { var wi = await work.Begin(owner, $"stage:2:implement:{i}", $"Stage 2 Implement Slot {i + 1}: {goal}", 1, convKey, ct); implIds[i] = wi.WorkId; }
            var w3 = await work.Begin(owner, "stage:3:guardian", $"Stage 3 Guardian: {goal}", 1, convKey, ct);
            await work.Block(w3.WorkId, new WorkBlockReason.DependencyBlock(implIds), 0, ct);
            var w4 = await work.Begin(owner, "stage:4:aspire-verify", $"Stage 4 Aspire Verify: {goal}", 1, convKey, ct);
            await work.Block(w4.WorkId, new WorkBlockReason.DependencyBlock([w3.WorkId]), 0, ct);
            await work.Complete(w1.WorkId, ct);
            await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply("ino", $"Stage 1 done (route={route}, slots={implIds.Length}, docs={docs.Length}, tools={prep.PreferredTools.Length}).", ct: ct);
        }
        """;

    private static string ImplementerScript() => """
        using System;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Agents;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (!c.Key.StartsWith("stage:2:implement", StringComparison.Ordinal) || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }
            var wb = Brain.Get<IInoWorkbench>();
            var slot = await wb.PrepareWorktree(c.WorkId, null, null, ct);
            await Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(new AgentTurnRequest("ino", c.ConversationKey, $"[Self-Hosting Stage 2 Slot '{slot.WorktreeId}' on branch '{slot.BranchName}'] Implement <=250 LOC C# / <=350 LOC Dart, 0 comments: {c.Title}", ModelId: "gemini-4-neon-low"), ct);
            await Brain.Get<IWork>().Complete(c.WorkId, ct);
        }
        """;
}
