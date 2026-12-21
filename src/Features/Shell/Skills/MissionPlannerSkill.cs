using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

public static class MissionPlannerSkill
{
    public const string SkillId = "intochat/mission-planner";
    public const string DecomposeScriptId = "planner/decompose-mission";

    private static readonly Lazy<SkillBundle> Cached = new(Build);
    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build() => ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
        SkillId,
        "Mission Planner",
        "Decomposes engineering and multi-step intents into a contract-first IMissionOrchestrator DAG with disjoint OwnedPaths, Gemini Neon (Low) grounding, and terminal verification gates.",
        "compass",
        "Orchestration",
        ["ai.orchestration", "ai.runtime", "ai.resonance", "ai.decision-gate", "ai.entity.docs", "ino.workbench", "roslyn.codegraph", "conversation"],
        [],
        BuildZettels(),
        [new(DecomposeScriptId, DecomposeScript(), string.Empty)],
        BuildFeatures(),
        0.95,
        0.50,
        0.90));

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:planner-contract-first-disjoint-dag", "Decompose every multi-step mission into a contract-first Stage 1, parallel disjoint OwnedPaths implementation stages, and a terminal runtime-sentinel verification stage.", KnotModality.StablePattern, "skill:intochat/mission-planner", ["knot:mission-planner", "knot:disjoint-owned-paths", "knot:dag", "contract:ai.orchestration"], 1.28f),
        new("zettel:planner-codegraph-mslearn-grounding", "Ground mission decomposition in IResonanceField past lessons, ICodeGraph symbol topology, and IDocumentationEntity official docs before calling IMissionOrchestrator.PlanMission.", KnotModality.StablePattern, "skill:intochat/mission-planner", ["knot:codegraph", "knot:mslearn", "knot:grounding", "contract:roslyn.codegraph", "contract:ai.entity.docs"], 1.25f),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("planner/mission-planner.feature", """
            Feature: Contract-First Disjoint Mission Planning
              As an IntoChat OS brain
              I want multi-step goals decomposed into a validated IMissionOrchestrator DAG with disjoint OwnedPaths
              So that parallel bounded subagents execute safely without merge conflicts and verify before completion

              Scenario: Planner decomposes routed mission intent into disjoint DAG stages
                Given an ExperienceRequestRouted signal arrives for "mission-planner"
                When MissionPlannerSkill grounds symbols via Codegraph and plans the mission
                Then IMissionOrchestrator.PlanMission creates a DAG ending with a runtime-sentinel verification stage
            """),
    ];

    private static string DecomposeScript() => string.Join('\n', DecomposeHeader(), DecomposeBody());

    private static string DecomposeHeader() => """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text.Json;
        using DigitalBrain;
        using IntoChat.OS.Modules.AI.Agents;
        using IntoChat.OS.Modules.AI.Decisions;
        using IntoChat.OS.Modules.AI.Entities;
        using IntoChat.OS.Modules.AI.Orchestration;
        using IntoChat.OS.Modules.AI.Resonance;
        using IntoChat.OS.Modules.Apps.DevBox;
        using IntoChat.OS.Modules.Flutter.Conversations;
        using IntoChat.OS.Modules.Microsoft.Roslyn;

        const string planSchema = "{\"type\":\"object\",\"properties\":{\"stages\":{\"type\":\"array\",\"items\":{\"type\":\"object\",\"properties\":{\"stageId\":{\"type\":\"string\"},\"title\":{\"type\":\"string\"},\"specialistId\":{\"type\":\"string\"},\"objective\":{\"type\":\"string\"},\"dependsOn\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"ownedPaths\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"isolated\":{\"type\":\"boolean\"}}}}}}";

        await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
        {
            var req = ev.Signal;
            var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
            if (target is not ("mission-planner" or "planner" or "plan" or "intochat/mission-planner")) { continue; }
            var goal = string.IsNullOrWhiteSpace(req.Text) ? "Plan and verify requested IntoChat OS task" : req.Text.Trim();
            var convKey = IConversation.KeyOf(req.Id);
            var orch = Brain.Get<IMissionOrchestrator>();
            var prep = await Brain.Get<IResonanceField>().PrepareTurn(goal, convKey, "chat", null, ct);
            var gate = await Brain.Get<IDecisionGate>().EvaluateAsync(new DecisionStimulus("intochat/senior-csharp-ddd-architect", goal, ["architect-plan-required", "instant-edit", "parallel-orchestrated-slots"]), ct);
            var route = string.IsNullOrWhiteSpace(gate.ChosenAction) ? "architect-plan-required" : gate.ChosenAction;
            var symbolLines = new List<string>();
            try
            {
                var symbolSearch = await Brain.Get<ICodeGraph>().SearchSymbols("default", goal, 8, ct);
                symbolLines.AddRange(symbolSearch.Symbols.Take(6).Select(static s => $"{s.Name} ({s.RelativePath})"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                try
                {
                    var wbHits = await Brain.Get<IInoWorkbench>().RoslynSearchSymbols(goal, null, 8, ct);
                    symbolLines.AddRange(wbHits.Take(6).Select(static s => $"{s.Name} ({s.RelativePath})"));
                }
                catch (Exception wbEx) when (wbEx is not OperationCanceledException) { }
            }
            var docs = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(goal, 3, ct);
        """;

    private static string DecomposeBody() => """
            var symbolContext = string.Join(", ", symbolLines);
            var docContext = string.Join("; ", docs.Take(3).Select(static d => d.Title));
            var stages = new List<MissionStageSpec>();
            try
            {
                var ask = await Brain.Get<IAgentRuntime>().ExecuteBoundedStepAsync(new AgentAskRequest(
                    Prompt: $"Goal: {goal}\nRoute: {route}\nSymbols: {symbolContext}\nDocs: {docContext}\nResonanceTools: {string.Join(", ", prep.PreferredTools)}",
                    Instructions: "Decompose the goal into 1 to 3 concise implementation stages with strictly disjoint non-overlapping ownedPaths (concrete directory or file prefixes, never '*' across concurrent stages) and valid dependsOn IDs. Do not include a final verify stage; the orchestrator appends runtime-sentinel automatically.",
                    SpecialistHandle: "mission-planner",
                    ResponseSchemaJson: planSchema,
                    Model: "gemini-4-neon-low",
                    MaxSteps: 2), $"plan:{req.EntryId.Value}", ct);
                var raw = (ask.Answer ?? "{}").Trim();
                var a = raw.IndexOf('{');
                var b = raw.LastIndexOf('}');
                using var doc = JsonDocument.Parse(a >= 0 && b >= a ? raw[a..(b + 1)] : "{}");
                if (doc.RootElement.TryGetProperty("stages", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    var idx = 0;
                    foreach (var item in arr.EnumerateArray())
                    {
                        idx++;
                        var sid = item.TryGetProperty("stageId", out var pId) && !string.IsNullOrWhiteSpace(pId.GetString()) ? pId.GetString()!.Trim() : $"stage:{idx}:exec";
                        var title = item.TryGetProperty("title", out var pTitle) && !string.IsNullOrWhiteSpace(pTitle.GetString()) ? pTitle.GetString()!.Trim() : $"Stage {idx}: {goal}";
                        var obj = item.TryGetProperty("objective", out var pObj) && !string.IsNullOrWhiteSpace(pObj.GetString()) ? pObj.GetString()!.Trim() : goal;
                        var deps = item.TryGetProperty("dependsOn", out var pDeps) && pDeps.ValueKind == JsonValueKind.Array ? pDeps.EnumerateArray().Select(static x => x.GetString() ?? "").Where(static x => x.Length > 0).ToArray() : [];
                        var owned = item.TryGetProperty("ownedPaths", out var pOwn) && pOwn.ValueKind == JsonValueKind.Array ? pOwn.EnumerateArray().Select(static x => x.GetString() ?? "").Where(static x => x.Length > 0 && x != "*").ToArray() : [];
                        var iso = item.TryGetProperty("isolated", out var pIso) && pIso.ValueKind == JsonValueKind.True ? WorkspaceIsolation.IsolatedWorktree : WorkspaceIsolation.None;
                        stages.Add(new MissionStageSpec(sid, title, "disciplined-executor", obj, deps, iso, VerificationPolicy.None, owned.Length > 0 ? owned : [$"scope/stage-{idx}"]));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { stages.Clear(); }
            if (stages.Count == 0)
            {
                stages.Add(new MissionStageSpec("stage:1:analysis", $"Analyze & Ground: {goal}", "disciplined-executor", $"Inspect symbols ({symbolContext}) and formulate exact contract plan for: {goal}", [], WorkspaceIsolation.None, VerificationPolicy.None, ["docs/analysis"]));
                stages.Add(new MissionStageSpec("stage:2:execute", $"Execute Bounded Step: {goal}", "disciplined-executor", goal, ["stage:1:analysis"], route == "instant-edit" ? WorkspaceIsolation.None : WorkspaceIsolation.IsolatedWorktree, VerificationPolicy.None, ["src"]));
            }
            var validIds = stages.Select(static s => s.StageId).ToHashSet(StringComparer.Ordinal);
            for (var i = 0; i < stages.Count; i++)
            {
                var filteredDeps = stages[i].DependsOn.Where(d => validIds.Contains(d) && !string.Equals(d, stages[i].StageId, StringComparison.Ordinal)).ToArray();
                if (filteredDeps.Length != stages[i].DependsOn.Length) { stages[i] = stages[i] with { DependsOn = filteredDeps }; }
            }
            var terminalDeps = stages.Select(static s => s.StageId).ToArray();
            var verifyPolicy = route == "instant-edit" ? VerificationPolicy.BuildAndDiagnostics : VerificationPolicy.AspireOtlpZeroError;
            stages.Add(new MissionStageSpec("stage:verify:sentinel", $"Runtime Sentinel Gate: {goal}", "runtime-sentinel", $"Verify diagnostics and runtime telemetry for: {goal}", terminalDeps, WorkspaceIsolation.None, verifyPolicy));
            MissionSnapshot mission;
            try { mission = await orch.PlanMission(new MissionPlanSpec("mission.planner", $"plan:{req.EntryId.Value}", goal, convKey, stages.ToArray()), ct); }
            catch (InvalidOperationException)
            {
                for (var i = 1; i < stages.Count - 1; i++) { stages[i] = stages[i] with { DependsOn = [stages[i - 1].StageId] }; }
                mission = await orch.PlanMission(new MissionPlanSpec("mission.planner", $"plan:{req.EntryId.Value}", goal, convKey, stages.ToArray()), ct);
            }
            await Brain.Get<IConversation>(convKey).PostReply("ino", $"Planned mission `{mission.MissionId}` ({mission.Stages.Length} stages, route=`{route}`, symbols={symbolLines.Count}, docs={docs.Length}).", ct: ct);
        }
        """;
}
