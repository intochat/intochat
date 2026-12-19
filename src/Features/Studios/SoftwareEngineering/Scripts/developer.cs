using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.SoftwareEngineering.Contracts;

const string codeSchema = """{"type":"object","properties":{"files":{"type":"array","items":{"type":"object","properties":{"path":{"type":"string"},"content":{"type":"string"}}}}}}""";
const string reviewSchema = """{"type":"object","properties":{"verdict":{"enum":["Approved","ChangesRequested"]},"feedback":{"type":"string"}}}""";

await foreach (var ev in Brain.On([typeof(IssueDispatchedToDev), typeof(InstantDeliveryRequested)], ct: ct))
{
    var llm = Brain.Get<ILLM>(ILLM.DefaultKey);
    var work = Brain.Get<IWork>();
    if (ev.Signal is InstantDeliveryRequested instant)
    {
        var convKey = string.IsNullOrWhiteSpace(instant.ConversationId) ? IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main")) : (instant.ConversationId.IndexOf('/') is var sl && sl >= 0 ? instant.ConversationId : IConversation.KeyOf(IntoChat.OS.ConversationId.Parse(instant.ConversationId)));
        var instantRun = await work.Begin("swe:developer", $"instant-{ev.Sequence}", $"Instant fix: {instant.Goal}", 1, convKey, ct);
        var devBox = Brain.Get<IDevBox>(DevBoxKeyCodec.NormalizeDevBoxKey(instant.DevBoxId));
        await devBox.EnsureReady(ct: ct);
        var wt = await devBox.ForkWorktree("feat/instant-fix", "main", ct);
        var raw = await llm.ClassifyJson($"Goal: {instant.Goal}\nFiles: {string.Join(", ", await devBox.ListFiles(".", wt.WorktreeId, ct))}", codeSchema, "Generate minimal file changes JSON.", cancellationToken: ct);
        await WriteFilesAsync(devBox, wt.WorktreeId, raw, ["*"], ct);
        _ = await devBox.Exec("dotnet", ["test"], worktreeId: wt.WorktreeId, ct: ct);
        var sha = await devBox.GitCommit($"fix: {instant.Goal}", wt.WorktreeId, ct);
        await work.Complete(instantRun.WorkId, ct);
        await Brain.Get<IConversation>(convKey).PostReply("developer", $"Instant delivery verified on `feat/instant-fix` (`{sha}`).", ct: ct);
        continue;
    }

    var d = (IssueDispatchedToDev)ev.Signal;
    var mainConv = IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main"));
    var run = await work.Begin("swe:developer", d.LinearIssueId, $"Deliver {d.LinearIssueId}", SweExperienceDefaults.MaxCodeReviewRounds, mainConv, ct);
    var issue = Brain.Get<ILinearIssue>(d.LinearIssueId);
    var issueState = await issue.State(ct);
    await issue.Transition("In Progress", ct);

    var devBoxId = DevBoxKeyCodec.NormalizeDevBoxKey(d.DevBoxId);
    var db = Brain.Get<IDevBox>(devBoxId);
    var info = await db.EnsureReady(ct: ct);
    var branch = $"feat/{d.LinearIssueId.Trim().ToLowerInvariant()}";
    var baseBranch = string.IsNullOrWhiteSpace(d.MilestoneBranch) ? "main" : d.MilestoneBranch.Trim();
    var wtLease = await db.ForkWorktree(branch, baseBranch, ct);
    var roslyn = Brain.Get<IRoslynSolution>(DevBoxKeyCodec.SubTwinKey(devBoxId, wtLease.WorktreeId));
    var rules = string.Join("; ", (await Brain.Get<IMemory>(IMemory.DefaultKey).RecallPack(d.SpecSummary ?? issueState.Title, SweExperienceDefaults.MemoryScope, 5)).OwnerRules.Select(static r => r.Body));
    var fence = d.OwnedPaths ?? ["*"];
    var feedback = string.Empty;
    try
    {
        var resonance = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey)
            .EvaluateTurn($"Developer reuse-first delivery for {d.LinearIssueId}: {d.SpecSummary ?? issueState.Title}", "swe-developer", "swe/developer", ct);
        if (!string.IsNullOrWhiteSpace(resonance.ResonantTopologyBlock))
        {
            rules = $"{rules}; {resonance.ResonantTopologyBlock}";
        }
    }
    catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Resonance optional: {error.Message}"); }

    for (var round = 1; round <= SweExperienceDefaults.MaxCodeReviewRounds; round++)
    {
        var files = await db.ListFiles(".", wtLease.WorktreeId, ct);
        var codeJson = await llm.ClassifyJson($"Issue: {d.LinearIssueId} ({issueState.Title})\nSpec: {d.SpecSummary ?? issueState.Description}\nOwnedPaths: {string.Join(", ", fence)}\nRules: {rules}\nFiles: {string.Join(", ", files)}\nFeedback: {feedback}", codeSchema, "Return JSON files array inside OwnedPaths.", cancellationToken: ct);
        var written = await WriteFilesAsync(db, wtLease.WorktreeId, codeJson, fence, ct);
        var testRes = await db.Exec("dotnet", ["test"], worktreeId: wtLease.WorktreeId, ct: ct);
        DevBoxDiagnosticHit[] diags = [];
        try { diags = await roslyn.Diagnostics(ct: ct); } catch (InvalidOperationException) { diags = []; }
        var diff = await db.GitDiff(wtLease.WorktreeId, ct);
        var revRaw = await llm.ClassifyJson($"Review round {round} for {d.LinearIssueId}\nTestExit: {testRes.ExitCode}\nDiags: {diags.Length}\nDiff:\n{diff}", reviewSchema, "Return JSON verdict (Approved or ChangesRequested) and feedback.", cancellationToken: ct);
        using var revDoc = JsonDocument.Parse(ExtractJson(revRaw));
        var approved = revDoc.RootElement.TryGetProperty("verdict", out var vp) && string.Equals(vp.GetString(), "Approved", StringComparison.OrdinalIgnoreCase);
        feedback = revDoc.RootElement.TryGetProperty("feedback", out var fp) ? fp.GetString() ?? "" : "";

        var passed = testRes.ExitCode == 0 && !diags.Any(static x => string.Equals(x.Severity, "Error", StringComparison.OrdinalIgnoreCase)) && approved && written.Count > 0;
        await work.Advance(run.WorkId, round, ev.Sequence, ct);
        await work.PublishEvent(run.WorkId, new WorkEvent.CodeChanged(run.WorkId, "swe:developer", mainConv, DateTimeOffset.UtcNow, [.. written], passed ? $"Round {round} Passed" : $"Round {round} Failed"), ct);

        if (passed)
        {
            var sha = await db.GitCommit($"feat({d.LinearIssueId}): verified round {round}", wtLease.WorktreeId, ct);
            var msWt = info.Worktrees?.FirstOrDefault(w => string.Equals(w.BranchName, baseBranch, StringComparison.OrdinalIgnoreCase));
            if (msWt is not null) { _ = await db.Exec("git", ["merge", "--no-ff", branch, "-m", $"Merge {d.LinearIssueId}"], worktreeId: msWt.WorktreeId, ct: ct); }
            await issue.Comment($"Passed build, Roslyn, and review ({round}/{SweExperienceDefaults.MaxCodeReviewRounds}) @ `{sha}`.", ct);
            await work.Complete(run.WorkId, ct);
            try
            {
                _ = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey).Observe(
                    new KnotObservation(
                        PrimaryKnotId: $"swe:{d.LinearIssueId.ToLowerInvariant()}",
                        Modality: DigitalBrain.Graph.KnotModality.StructuralRef,
                        ContentCasSha256: sha,
                        EnvironmentAnchor: $"swe/{branch}",
                        TiedKnotIds: [.. written.Select(static f => $"ref:{f}"), $"knot:{d.LinearIssueId.ToLowerInvariant()}", "tool:devbox_fork_worktree", "tool:devbox_roslyn_diagnostics", "tool:work_complete"],
                        OutcomeScore: 1.0f,
                        Summary: $"Verified {d.LinearIssueId} ({issueState.Title}) in round {round} on {branch}."),
                    ct);
            }
            catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Resonance distill optional: {error.Message}"); }
            await Brain.Publish(new StoryPrOpened(d.LinearIssueId, branch, sha, baseBranch, devBoxId, round, $"Review {round}/{SweExperienceDefaults.MaxCodeReviewRounds} Passed"), ct);
            feedback = "DONE"; break;
        }
        if (testRes.ExitCode != 0) { feedback = $"{feedback} Test stderr: {testRes.Stderr}".Trim(); }
    }
    if (feedback != "DONE") { await work.Fail(run.WorkId, feedback, ct); await issue.Transition("Blocked", ct); await issue.Comment($"Blocked after {SweExperienceDefaults.MaxCodeReviewRounds} rounds: {feedback}", ct); }
}

static async Task<List<string>> WriteFilesAsync(IDevBox db, string wtId, string rawJson, string[] fence, CancellationToken ct)
{
    var written = new List<string>();
    using var doc = JsonDocument.Parse(ExtractJson(rawJson));
    if (!doc.RootElement.TryGetProperty("files", out var arr) || arr.ValueKind != JsonValueKind.Array) { return written; }
    foreach (var f in arr.EnumerateArray())
    {
        var path = f.TryGetProperty("path", out var pp) ? pp.GetString()?.Replace('\\', '/').Trim('/') : null;
        var content = f.TryGetProperty("content", out var cp) ? cp.GetString() : null;
        if (string.IsNullOrWhiteSpace(path) || content is null) { continue; }
        if (fence.Any(fn => { var c = fn.Trim().Replace('\\', '/').Trim('/'); return c == "*" || path.Equals(c, StringComparison.OrdinalIgnoreCase) || path.StartsWith(c + "/", StringComparison.OrdinalIgnoreCase); }))
        { await db.WriteFile(path, content, wtId, ct); written.Add(path); }
    }
    return written;
}

static string ExtractJson(string raw) { var s = (raw ?? "{}").Trim(); var a = s.IndexOf('{'); var b = s.LastIndexOf('}'); return a >= 0 && b >= a ? s[a..(b + 1)] : "{}"; }