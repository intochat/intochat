using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.Chat;
using IntoChat.Modules.AI.Memory;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.AI.Orchestration;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Modules.Linear;
using IntoChat.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;

const string schema = """{"type":"object","properties":{"kind":{"enum":["rule","instant","planned"]},"ruleText":{"type":"string"},"projectSlug":{"type":"string"},"milestoneSlug":{"type":"string"},"stories":{"type":"array","items":{"type":"object","properties":{"title":{"type":"string"},"description":{"type":"string"},"blockedBy":{"type":"array","items":{"type":"integer"}}}}}}}""";

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var routed = ev.Signal;
    var target = routed.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("software-engineering" or "into-chat/software-engineering" or "swe" or "swe-intake" or "pm" or "architect")) { continue; }

    var entryKey = string.IsNullOrWhiteSpace(routed.EntryId.Value) ? $"turn-{ev.Sequence}" : $"{routed.Id.Value}:{routed.EntryId.Value}";
    var runId = OrchestrationId.From("swe:intake", entryKey);
    var orch = Brain.Get<IOrchestrator>(runId);
    var existing = await orch.Inspect(runId, ct);
    if (existing is { Phase: TaskPhase.Completed }) { continue; }
    var convKey = ChatDefaults.KeyOf(routed.Id);
    await orch.Start("swe:intake", entryKey, $"Intake: {routed.Text}", convKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Intake: {routed.Text}", TotalSteps: 2)], ct: ct);

    var goal = routed.Text?.Trim() ?? string.Empty;
    var memory = Brain.Get<IMemory>(IMemory.DefaultKey);
    var llm = Brain.Get<ILLM>(ILLM.DefaultKey);
    var devBox = Brain.Get<IDevBox>(SweExperienceDefaults.DefaultDevBoxKey);

    var pathMatch = Regex.Match(goal, @"""(?<p>(?:[A-Za-z]:\\|/(?:workspace|work|repos|src|tmp|var)/)[^""]+)""", RegexOptions.CultureInvariant);
    var dbInfo = await devBox.Status(ct);
    if (dbInfo.Lifecycle != DevBoxLifecycleState.Ready)
    {
        try { await devBox.EnsureReady(pathMatch.Success ? new DevBoxSpec(WorkspaceRoot: pathMatch.Groups["p"].Value, DefaultBranch: "main") : null, ct); }
        catch (UnauthorizedAccessException) { await devBox.EnsureReady(null, ct); }
    }

    var pack = await memory.RecallPack(string.IsNullOrWhiteSpace(goal) ? "swe" : goal, SweExperienceDefaults.MemoryScope, 6);
    var rules = string.Join("; ", pack.OwnerRules.Select(static r => r.Body).Where(static b => !string.IsNullOrWhiteSpace(b)));
    var raw = await llm.ClassifyJson($"Request: {goal}\nOwnerRules: {rules}", schema, "Classify SWE request as rule, instant (<=2 files), or planned (projectSlug, milestoneSlug, stories with title, description, blockedBy indices).", cancellationToken: ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1), ct);

    var s = (raw ?? "{}").Trim(); var a = s.IndexOf('{'); var b = s.LastIndexOf('}');
    using var doc = JsonDocument.Parse(a >= 0 && b >= a ? s[a..(b + 1)] : "{}");
    var root = doc.RootElement;
    var kind = root.TryGetProperty("kind", out var kp) ? kp.GetString() : "planned";

    if (string.Equals(kind, "rule", StringComparison.OrdinalIgnoreCase))
    {
        var ruleText = root.TryGetProperty("ruleText", out var rp) && !string.IsNullOrWhiteSpace(rp.GetString()) ? rp.GetString()!.Trim() : goal;
        await memory.RememberRule("swe-owner-rule", ruleText, SweExperienceDefaults.MemoryScope, 9);
        await Brain.SendAsync(new PostChatAssistantReply(convKey, "architect", $"Stored standing rule in `{SweExperienceDefaults.MemoryScope}`: \"{ruleText}\"."), ct);
        await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
        continue;
    }

    if (string.Equals(kind, "instant", StringComparison.OrdinalIgnoreCase))
    {
        await Brain.SendAsync(new PostChatAssistantReply(convKey, "ino", "Routing small targeted fix to instant delivery."), ct);
        await Brain.Publish(new InstantDeliveryRequested(routed.Id.Value, SweExperienceDefaults.DefaultDevBoxKey, goal), ct);
        await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
        continue;
    }

    var projectSlug = root.TryGetProperty("projectSlug", out var pp) && !string.IsNullOrWhiteSpace(pp.GetString()) ? pp.GetString()!.Trim().ToLowerInvariant() : "swe-feature";
    var milestoneSlug = root.TryGetProperty("milestoneSlug", out var mp) && !string.IsNullOrWhiteSpace(mp.GetString()) ? mp.GetString()!.Trim().ToLowerInvariant() : $"{projectSlug}-mvp";
    await Brain.Get<ILinearProject>(projectSlug).EnsureMilestone(milestoneSlug, goal, ct);
    var team = Brain.Get<ILinearTeam>(SweExperienceDefaults.DefaultLinearTeam);
    var graph = Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);

    var created = new List<(string Id, string Desc, string[] Deps)>();
    if (root.TryGetProperty("stories", out var storiesEl) && storiesEl.ValueKind == JsonValueKind.Array)
    {
        foreach (var item in storiesEl.EnumerateArray())
        {
            var title = item.TryGetProperty("title", out var tp) ? tp.GetString() ?? "Story" : "Story";
            var desc = item.TryGetProperty("description", out var dp) ? dp.GetString() ?? goal : goal;
            var deps = item.TryGetProperty("blockedBy", out var bp) && bp.ValueKind == JsonValueKind.Array
                ? bp.EnumerateArray().Where(static x => x.TryGetInt32(out var idx) && idx >= 0).Select(x => x.GetInt32()).Where(idx => idx < created.Count).Select(idx => created[idx].Id).ToArray()
                : [];
            var summary = await team.CreateIssue(title, $"{desc}\n\nGoal: {goal}\nOwner Rules: {rules}", projectSlug, milestoneSlug, priority: 2, labels: ["swe"], ct: ct);
            var issue = Brain.Get<ILinearIssue>(summary.Identifier);
            await issue.Transition("Backlog", ct);
            if (deps.Length > 0) { await issue.UpdateSpec(addBlockedBy: deps, ct: ct); }
            foreach (var dep in deps) { await graph.UpsertRelationshipAsync("Issue", "id", dep, "BLOCKS", "Issue", "id", summary.Identifier, ct: ct); }
            created.Add((summary.Identifier, desc, deps));
        }
    }

    await Brain.SendAsync(new PostChatAssistantReply(convKey, "architect", $"Planned `{projectSlug}` milestone `{milestoneSlug}` ({created.Count} stories: {string.Join(", ", created.Select(static x => x.Id))})."), ct);
    foreach (var st in created)
    {
        var depTag = st.Deps.Length > 0 ? $" [DependsOn:{string.Join(",", st.Deps)}]" : string.Empty;
        await Brain.Publish(new StoryRefinementRequested(st.Id, SweExperienceDefaults.DefaultDevBoxKey, $"{st.Desc}{depTag} | {goal}", milestoneSlug, projectSlug, routed.Id.Value), ct);
    }
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
}
