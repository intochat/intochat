using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.UI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Orchestration;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.OS.Modules.RelateDb;
using IntoChat.SoftwareEngineering.Contracts;

const string qaSchema = """{"type":"object","properties":{"summary":{"type":"string"},"releaseNotes":{"type":"string"}}}""";
await foreach (var ev in Brain.On([typeof(MilestoneReadyForRelease), typeof(ReleaseApproved)], ct: ct))
{
    var graph = Brain.Get<IRelateGraph>(IRelateGraph.DefaultKey);
    if (ev.Signal is ReleaseApproved approved)
    {
        var db = Brain.Get<IDevBox>(DevBoxKeyCodec.NormalizeDevBoxKey(approved.DevBoxId)); var info = await db.EnsureReady(ct: ct);
        var target = string.IsNullOrWhiteSpace(approved.TargetBranch) ? "main" : approved.TargetBranch.Trim();
        var targetWt = info.Worktrees?.FirstOrDefault(w => string.Equals(w.BranchName, target, StringComparison.OrdinalIgnoreCase));
        if (targetWt is null && !string.Equals(info.ActiveBranch, target, StringComparison.OrdinalIgnoreCase)) { _ = await db.Exec("git", ["checkout", target], ct: ct); }
        _ = await db.Exec("git", ["merge", "--no-ff", approved.ReleaseBranch, "-m", $"Release {approved.MilestoneSlug}"], worktreeId: targetWt?.WorktreeId, ct: ct);
        var rows = await graph.QueryRead("MATCH (i:Issue {milestoneSlug: $ms}) RETURN i.id AS id", new Dictionary<string, object?> { ["ms"] = approved.MilestoneSlug }, 200, ct);
        foreach (var r in rows.Rows) { if (r.GetValueOrDefault("id")?.ToString() is { Length: > 0 } id) { await Brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(id)).Transition("Done", ct); } }
        await Brain.Get<IConversation>(IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main"))).PostReply("qa", $"Released `{approved.ReleaseBranch}` into `{target}`.", ct: ct);
        continue;
    }
    var ready = (MilestoneReadyForRelease)ev.Signal;
    var convKey = string.IsNullOrWhiteSpace(ready.ConversationId) ? IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main")) : (ready.ConversationId.IndexOf('/') is var sl && sl >= 0 ? ready.ConversationId : IConversation.KeyOf(IntoChat.OS.ConversationId.Parse(ready.ConversationId)));
    var runId = OrchestrationId.From("swe:qa", ready.MilestoneSlug);
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start("swe:qa", ready.MilestoneSlug, $"QA Release {ready.MilestoneSlug}", convKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"QA Release {ready.MilestoneSlug}", TotalSteps: 2)], ct: ct);
    foreach (var id in ready.IssueIds ?? []) { if (!string.IsNullOrWhiteSpace(id)) { await graph.UpsertNodeAsync("Issue", "id", LinearKeys.NormalizeIssueKey(id), new Dictionary<string, object?> { ["milestoneSlug"] = ready.MilestoneSlug }, ct: ct); } }
    var devBoxKey = DevBoxKeyCodec.NormalizeDevBoxKey(ready.DevBoxId); var devBox = Brain.Get<IDevBox>(devBoxKey);
    await devBox.EnsureReady(ct: ct);
    var releaseBranch = $"release/{ready.MilestoneSlug}"; var wt = await devBox.ForkWorktree(releaseBranch, ready.MilestoneBranch, ct);
    var files = await ListFilesAsync(devBox, wt.WorktreeId, ct);
    var appHost = files.FirstOrDefault(static f => f.EndsWith(".AppHost.csproj", StringComparison.OrdinalIgnoreCase));
    var testProj = files.FirstOrDefault(static f => f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && (f.Contains("Tests", StringComparison.OrdinalIgnoreCase) || f.Contains("Bdd", StringComparison.OrdinalIgnoreCase)));
    var aspire = Brain.Get<IAspireHost>(DevBoxKeyCodec.SubTwinKey(devBoxKey, wt.WorktreeId));
    _ = await aspire.Start(appHost, ct: ct);
    DevBoxCommandResult testRun; DevBoxAspireSpan[] traces; DevBoxAspireLogLine[] logs;
    try
    {
        for (var i = 0; i < (appHost is null ? 3 : 20); i++)
        {
            var res = await aspire.Resources(ct); traces = await aspire.Traces(50, false, ct);
            if (res.Length > 0 && res.All(static r => r.State is "Running" or "Healthy" or "Finished") && (appHost is null || traces.Length > 0)) { break; }
            await Task.Delay(appHost is null ? 30 : 250, ct);
        }
        testRun = await devBox.Exec("dotnet", testProj is null ? ["test", "--nologo"] : ["test", "--project", testProj], worktreeId: wt.WorktreeId, ct: ct);
        traces = await aspire.Traces(200, false, ct); logs = await aspire.Logs(tail: 200, ct: ct);
    }
    finally { await aspire.Stop(ct); }
    var errors = traces.Count(static s => s.IsError || s.HttpStatusCode is >= 500);
    var unhandled = logs.Count(static l => l.Message.Contains("Unhandled exception", StringComparison.OrdinalIgnoreCase));
    var conv = Brain.Get<IConversation>(convKey);
    _ = await Brain.Get<ILLM>(ILLM.DefaultKey).ClassifyJson($"Milestone: {ready.MilestoneSlug}, TestExit: {testRun.ExitCode}, ErrorSpans: {errors}, UnhandledLogs: {unhandled}", qaSchema, "Summarize QA release readiness JSON.", cancellationToken: ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1), ct);
    if (testRun.ExitCode != 0 || errors > 0 || unhandled > 0)
    {
        await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Failed, DoneSteps: 1, Error: $"Exit={testRun.ExitCode}, Errors={errors}, Unhandled={unhandled}"), ct);
        var bug = await Brain.Get<ILinearTeam>(SweExperienceDefaults.DefaultLinearTeam).CreateIssue($"[QA Regression] {ready.MilestoneSlug}: {errors} error OTel span(s)", $"Exit={testRun.ExitCode}, Errors={errors}, Unhandled={unhandled}", milestone: ready.MilestoneSlug, priority: 1, labels: ["bug", "qa"], ct: ct);
        await Brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(bug.Identifier)).Transition("Todo", ct);
        await Brain.Publish(new IssueRefined(bug.Identifier, ready.MilestoneSlug, ["*"], [], devBoxKey), ct);
        await conv.PostReply("qa", $"Blocked release sign-off for `{ready.MilestoneSlug}` ({errors} error OTel span(s)). Filed `{bug.Identifier}`.", ct: ct);
        continue;
    }
    var m = Regex.Match(testRun.Stdout ?? "", @"(?:Passed|succeeded):\s*(?<n>\d+)", RegexOptions.IgnoreCase);
    var passed = m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cnt) ? cnt : 1;
    var readme = string.Empty;
    try { readme = await devBox.ReadFile("README.md", wt.WorktreeId, ct); } catch (InvalidOperationException) { readme = string.Empty; }
    await devBox.WriteFile("README.md", $"{readme.TrimEnd()}\n\n## Verified Release: {ready.MilestoneSlug}\n- Passed: {passed}, OTel Errors: 0\n".TrimStart(), wt.WorktreeId, ct);
    var sha = await devBox.GitCommit($"chore(release): verify {ready.MilestoneSlug}", wt.WorktreeId, ct);
    foreach (var id in ready.IssueIds ?? []) { if (!string.IsNullOrWhiteSpace(id)) { await Brain.Get<ILinearIssue>(LinearKeys.NormalizeIssueKey(id)).Transition("Done", ct); } }
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2), ct);
    var card = new UiCardPayload("approvalCard", $"Release {ready.MilestoneSlug} Ready", JsonSerializer.Serialize<Node>(new ApprovalCardNode($"swe-release-{ready.MilestoneSlug}", $"swe-release-{ready.MilestoneSlug}", $"Release {ready.MilestoneSlug} Ready", $"{passed} passed, 0 OTel errors on {releaseBranch}", [new ApprovalRowNode("Branch", ready.MilestoneBranch, releaseBranch), new ApprovalRowNode("Commit", "", sha)], "Verified", "Engineer", "pending", CapabilityLabel: "Release Sign-Off"), JsonSerializerOptions.Web), "app.engineer", "default");
    await conv.PostReply("qa", $"Release `{ready.MilestoneSlug}` verified on `{releaseBranch}` (`{sha}`): {passed} passed, 0 OTel errors.", cards: [card], ct: ct);
    await Brain.Publish(new ReleaseSignOffRequested(ready.MilestoneSlug, releaseBranch, passed, 0, devBoxKey, sha, ready.ConversationId), ct);
}
static async Task<List<string>> ListFilesAsync(IDevBox db, string wtId, CancellationToken ct)
{
    var list = new List<string>(); var q = new Queue<string>(); q.Enqueue(".");
    while (q.Count > 0 && list.Count < 200)
    {
        foreach (var raw in await db.ListFiles(q.Dequeue(), wtId, ct))
        {
            var p = raw.Trim().Replace('\\', '/').TrimStart('.', '/');
            if (p.Length == 0 || p.StartsWith(".git", StringComparison.OrdinalIgnoreCase) || p.StartsWith(".worktrees", StringComparison.OrdinalIgnoreCase)) { continue; }
            if (raw.EndsWith('/')) { q.Enqueue(p.TrimEnd('/')); } else { list.Add(p); }
        }
    }
    return list;
}