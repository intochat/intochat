using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.Linear.Signals;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;

await foreach (var ev in Brain.On([typeof(IssueRefined), typeof(StoryPrOpened), typeof(LinearIssueTransitioned)], ct: ct))
{
    var graph = Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
    string? milestone = null;
    var devBoxId = SweExperienceDefaults.DefaultDevBoxKey;

    if (ev.Signal is IssueRefined refined && !string.IsNullOrWhiteSpace(refined.LinearIssueId))
    {
        var id = LinearKeys.NormalizeIssueKey(refined.LinearIssueId);
        milestone = string.IsNullOrWhiteSpace(refined.MilestoneSlug) ? "default" : refined.MilestoneSlug.Trim();
        devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(refined.DevBoxId);

        var devBox = Brain.Get<IDevBox>(devBoxId);
        var info = await devBox.EnsureReady(ct: ct);
        var branch = $"milestone/{milestone}";
        if (info.Worktrees?.Any(w => string.Equals(w.BranchName, branch, StringComparison.OrdinalIgnoreCase)) != true)
        {
            try { await devBox.GitInit("main", ct); } catch (InvalidOperationException) { branch = $"milestone/{milestone}"; }
            try { await devBox.ForkWorktree(branch, "main", ct); } catch (InvalidOperationException) { branch = $"milestone/{milestone}"; }
        }
        await graph.UpsertNodeAsync("Issue", "id", id, new Dictionary<string, object?> { ["milestoneSlug"] = milestone, ["devBoxId"] = devBoxId, ["status"] = "Todo", ["ownedPathsCsv"] = string.Join('|', refined.OwnedPaths ?? ["*"]), ["workerSlot"] = 0, ["specMarkdown"] = refined.SpecMarkdown ?? "" }, ct: ct);
        foreach (var dep in refined.DependsOn ?? []) { await graph.UpsertRelationshipAsync("Issue", "id", LinearKeys.NormalizeIssueKey(dep), "BLOCKS", "Issue", "id", id, ct: ct); }
    }
    else if (ev.Signal is StoryPrOpened pr && !string.IsNullOrWhiteSpace(pr.LinearIssueId))
    {
        var id = LinearKeys.NormalizeIssueKey(pr.LinearIssueId);
        var q = await graph.QueryRead("MATCH (i:Issue {id: $id}) RETURN i.milestoneSlug AS ms", new Dictionary<string, object?> { ["id"] = id }, 1, ct);
        milestone = q.Rows.FirstOrDefault()?.GetValueOrDefault("ms")?.ToString() ?? (pr.MilestoneBranch?.StartsWith("milestone/", StringComparison.OrdinalIgnoreCase) == true ? pr.MilestoneBranch["milestone/".Length..] : "default");
        devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(pr.DevBoxId);
        await Brain.Get<ILinearIssue>(id).Transition("In Review", ct);
        await graph.UpsertNodeAsync("Issue", "id", id, new Dictionary<string, object?> { ["milestoneSlug"] = milestone, ["devBoxId"] = devBoxId, ["status"] = "Built", ["workerSlot"] = 0 }, ct: ct);
    }
    else if (ev.Signal is LinearIssueTransitioned tr)
    {
        var id = LinearKeys.NormalizeIssueKey(tr.Identifier);
        var q = await graph.QueryRead("MATCH (i:Issue {id: $id}) RETURN i.milestoneSlug AS ms", new Dictionary<string, object?> { ["id"] = id }, 1, ct);
        milestone = q.Rows.FirstOrDefault()?.GetValueOrDefault("ms")?.ToString();
        if (!string.IsNullOrWhiteSpace(milestone)) { var st = tr.ToStatus?.Trim() ?? "Todo"; await graph.UpsertNodeAsync("Issue", "id", id, new Dictionary<string, object?> { ["status"] = st is "Done" or "In Review" ? "Built" : st }, ct: ct); }
    }

    if (string.IsNullOrWhiteSpace(milestone)) { continue; }
    var rows = await graph.QueryRead("MATCH (i:Issue {milestoneSlug: $milestone}) OPTIONAL MATCH (b:Issue)-[:BLOCKS]->(i) RETURN i.id AS id, i.status AS status, i.devBoxId AS devBoxId, i.ownedPathsCsv AS ownedPathsCsv, i.workerSlot AS workerSlot, i.specMarkdown AS spec, b.id AS blockerId", new Dictionary<string, object?> { ["milestone"] = milestone }, 500, ct);
    var byId = new Dictionary<string, (string Status, string DevBox, string[] Paths, int Slot, string? Spec, List<string> Blockers)>(StringComparer.OrdinalIgnoreCase);
    foreach (var r in rows.Rows)
    {
        var id = r.GetValueOrDefault("id")?.ToString();
        if (string.IsNullOrWhiteSpace(id)) { continue; }
        if (!byId.TryGetValue(id, out var entry))
        {
            var slot = int.TryParse(r.GetValueOrDefault("workerSlot")?.ToString(), out var s) ? s : 0;
            var spec = r.GetValueOrDefault("spec")?.ToString();
            entry = (r.GetValueOrDefault("status")?.ToString() ?? "Todo", DevBoxKeyCodec.NormalizeDevBoxKey(r.GetValueOrDefault("devBoxId")?.ToString()), (r.GetValueOrDefault("ownedPathsCsv")?.ToString() ?? "*").Split(['|', ','], StringSplitOptions.RemoveEmptyEntries), slot, string.IsNullOrWhiteSpace(spec) ? null : spec, []);
            byId[id] = entry;
        }
        if (r.GetValueOrDefault("blockerId")?.ToString() is { Length: > 0 } blocker) { entry.Blockers.Add(blocker); }
    }

    var usedSlots = byId.Values.Where(static x => x.Status is "In Progress" or "Assigned to Agent" && x.Slot > 0).Select(static x => x.Slot).ToHashSet();
    var activeFences = byId.Where(static x => x.Value.Status is "In Progress" or "Assigned to Agent").Select(static x => x.Value.Paths).ToList();
    foreach (var (id, item) in byId.OrderBy(static kv => kv.Key, StringComparer.OrdinalIgnoreCase))
    {
        if (item.Status is not ("Todo" or "Ready")) { continue; }
        var slot = Enumerable.Range(1, SweExperienceDefaults.DefaultMaxParallelWorkers).FirstOrDefault(s => !usedSlots.Contains(s));
        if (slot == 0 || item.Blockers.Any(b => !byId.TryGetValue(b, out var bs) || bs.Status is not ("Built" or "In Review" or "Done")) || activeFences.Any(a => Overlaps(item.Paths, a))) { continue; }

        usedSlots.Add(slot); activeFences.Add(item.Paths);
        var issue = Brain.Get<ILinearIssue>(id);
        await issue.Transition("In Progress", ct);
        await issue.Assign("@developer", ct);
        await graph.UpsertNodeAsync("Issue", "id", id, new Dictionary<string, object?> { ["status"] = "In Progress", ["workerSlot"] = slot }, ct: ct);
        await Brain.Publish(new IssueDispatchedToDev(id, $"milestone/{milestone}", item.DevBox, item.Paths, slot, milestone, item.Spec), ct);
    }

    var msCheck = await graph.QueryRead("MATCH (m:Milestone {slug: $milestone}) RETURN m.releaseEmitted AS emitted", new Dictionary<string, object?> { ["milestone"] = milestone }, 1, ct);
    if (byId.Count > 0 && byId.Values.All(static x => x.Status is "Built" or "In Review" or "Done") && !string.Equals(msCheck.Rows.FirstOrDefault()?.GetValueOrDefault("emitted")?.ToString(), "true", StringComparison.OrdinalIgnoreCase))
    {
        await graph.UpsertNodeAsync("Milestone", "slug", milestone, new Dictionary<string, object?> { ["releaseEmitted"] = "true" }, ct: ct);
        var msRunId = OrchestrationId.From("swe:milestone", milestone);
        var orch = Brain.Get<IOrchestrator>(msRunId);
        await orch.Start("swe:milestone", milestone, $"Milestone {milestone} Ready", IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main")), [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Milestone {milestone} Ready", TotalSteps: 1)], ct: ct);
        await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 1), ct);
        await Brain.Publish(new MilestoneReadyForRelease(milestone, $"milestone/{milestone}", devBoxId, [.. byId.Keys.Order(StringComparer.OrdinalIgnoreCase)]), ct);
    }
}

static bool Overlaps(string[] a, string[] b) => a.Any(x => b.Any(y =>
{
    var cx = x.Trim().Replace('\\', '/').Trim('/'); var cy = y.Trim().Replace('\\', '/').Trim('/');
    return cx == "*" || cy == "*" || cx.Equals(cy, StringComparison.OrdinalIgnoreCase) || cx.StartsWith(cy + "/", StringComparison.OrdinalIgnoreCase) || cy.StartsWith(cx + "/", StringComparison.OrdinalIgnoreCase);
}));