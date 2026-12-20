namespace IntoChat.OS.Apps.Skills;

internal static class SelfHostingFactoryScripts
{
    public static ExperienceBehaviorScript[] BuildAll() =>
    [
        new(SelfHostingFactorySkill.ResearchScriptId, ResearchScript(), string.Empty),
        new(SelfHostingFactorySkill.ImplementerScriptId, ImplementerScript(), string.Empty),
        new(SelfHostingFactorySkill.GuardianScriptId, GuardianScript(), string.Empty),
        new(SelfHostingFactorySkill.VerifierScriptId, VerifierScript(), string.Empty),
    ];

    private static string ResearchScript() => """
        using System;
        using DigitalBrain;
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

            var w1 = await work.Begin(owner, "stage:1:research", $"Stage 1 Research: {goal}", 3, convKey, ct);
            var w2 = await work.Begin(owner, "stage:2:implement", $"Stage 2 Slot Implement: {goal}", 2, convKey, ct);
            await work.Block(w2.WorkId, new WorkBlockReason.DependencyBlock([w1.WorkId]), 0, ct);
            var w3 = await work.Begin(owner, "stage:3:guardian", $"Stage 3 Guardian Review: {goal}", 2, convKey, ct);
            await work.Block(w3.WorkId, new WorkBlockReason.DependencyBlock([w2.WorkId]), 0, ct);
            var w4 = await work.Begin(owner, "stage:4:aspire-verify", $"Stage 4 Aspire OTLP Verify: {goal}", 2, convKey, ct);
            await work.Block(w4.WorkId, new WorkBlockReason.DependencyBlock([w3.WorkId]), 0, ct);

            var prep = await Brain.Get<IResonanceField>().PrepareTurn(goal, convKey, "chat", null, ct);
            await work.Advance(w1.WorkId, 1, 1, ct);
            var docs = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(goal, 3, ct);
            await work.Advance(w1.WorkId, 2, 2, ct);
            _ = await Brain.Get<ICodeGraph>().SearchSymbols("default", goal, 8, ct);
            await work.Advance(w1.WorkId, 3, 3, ct);
            await work.Complete(w1.WorkId, ct);

            await Brain.Get<IConversation>(IConversation.KeyOf(req.Id)).PostReply(
                "ino",
                $"Stage 1 Research complete ({docs.Length} official docs, {prep.PreferredTools.Length} resonant tools). Unblocking Stage 2 isolated slot.",
                ct: ct);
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
            if (!string.Equals(c.Key, "stage:2:implement", StringComparison.Ordinal) || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }

            var work = Brain.Get<IWork>();
            await work.Advance(c.WorkId, 1, 1, ct);
            var wb = Brain.Get<IInoWorkbench>();
            var slot = await wb.PrepareWorktree(c.WorkId, null, null, ct);
            var outcome = await Brain.Get<IAgentTurnEngine>().ExecuteTurnAsync(
                new AgentTurnRequest(
                    "ino",
                    c.ConversationKey,
                    $"[Self-Hosting Stage 2 Slot '{slot.WorktreeId}' on branch '{slot.BranchName}'] Implement within <=250 LOC C# / <=350 LOC Dart: {c.Title}",
                    ModelId: "gemini-4-neon-low"),
                ct);
            if (!outcome.Succeeded) { await work.Fail(c.WorkId, outcome.Error ?? "Gemini Neon (Low) slot turn failed.", ct); continue; }
            await work.Advance(c.WorkId, 2, 2, ct);
            await work.Complete(c.WorkId, ct);
        }
        """;

    private static string GuardianScript() => """
        using System;
        using System.Linq;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Apps.DevBox;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (!string.Equals(c.Key, "stage:3:guardian", StringComparison.Ordinal) || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }

            var work = Brain.Get<IWork>();
            await work.Advance(c.WorkId, 1, 1, ct);
            var wb = Brain.Get<IInoWorkbench>();
            var slots = await wb.ListWorktrees(ct);
            var activeSlot = slots.LastOrDefault();
            var diags = await wb.RoslynDiagnostics(null, null, activeSlot?.WorktreeId, 40, ct);
            var errors = diags.Where(static d => string.Equals(d.Severity, "Error", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (errors.Length > 0)
            {
                var reason = $"Guardian blocked merge ({errors.Length} Roslyn error(s): {errors[0].Id} {errors[0].Message}).";
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"ctx:guardian:{c.WorkId}", [$"err:{errors[0].Id}"], -1.0f, reason), ct);
                await work.Fail(c.WorkId, reason, ct);
                continue;
            }

            await work.Advance(c.WorkId, 2, 2, ct);
            await work.Complete(c.WorkId, ct);
        }
        """;

    private static string VerifierScript() => """
        using System;
        using DigitalBrain;
        using DigitalBrain.Graph;
        using IntoChat.Aspire;
        using IntoChat.OS.Modules.AI.Memory;
        using IntoChat.OS.Modules.AI.Resonance;

        await foreach (var ev in Brain.On<WorkChanged>(ct: ct))
        {
            var c = ev.Signal;
            if (!string.Equals(c.Key, "stage:4:aspire-verify", StringComparison.Ordinal) || !string.Equals(c.Phase, "running", StringComparison.OrdinalIgnoreCase) || c.Done > 0) { continue; }

            var work = Brain.Get<IWork>();
            await work.Advance(c.WorkId, 1, 1, ct);
            var aspire = Brain.Get<IAspire>();
            _ = await aspire.Resources();
            var telemetry = await aspire.TelemetrySnapshot("kernel-candidate", 100);
            if (telemetry.ErrorLogCount > 0 || telemetry.ErrorSpanCount > 0)
            {
                var err = $"Aspire OTLP verification failed: {telemetry.ErrorLogCount} error log(s), {telemetry.ErrorSpanCount} error span(s).";
                await Brain.Get<IResonanceField>().Inhibit(new KnotInhibition($"ctx:aspire:{c.WorkId}", ["gate:aspire-otlp-error"], -1.0f, err), ct);
                await work.Fail(c.WorkId, err, ct);
                continue;
            }

            await Brain.Get<IResonanceField>().Observe(
                new KnotObservation(
                    $"zettel:verified-epic-{c.WorkId}",
                    KnotModality.StablePattern,
                    null,
                    "skill:intochat/self-hosting-factory",
                    ["knot:self-hosting", "knot:gemini-neon-low", "knot:aspire-verified"],
                    null,
                    1.25f,
                    $"Verified self-hosting delivery with zero Aspire OTLP errors: {c.Title}"),
                ct);
            await work.Advance(c.WorkId, 2, 2, ct);
            await work.Complete(c.WorkId, ct);
        }
        """;
}
