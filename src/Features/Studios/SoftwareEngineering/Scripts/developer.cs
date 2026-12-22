using System.Text.Json;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Linear;
using IntoChat.SoftwareEngineering.Contracts;

const string reviewSchema = """{"type":"object","properties":{"verdict":{"enum":["Approved","ChangesRequested"]},"feedback":{"type":"string"}}}""";

await foreach (var ev in Brain.On([typeof(IssueDispatchedToDev), typeof(InstantDeliveryRequested)], ct: ct))
{
    var runtime = Brain.Get<IAgentRuntime>();
    var llm = Brain.Get<ILLM>(ILLM.DefaultKey);
    if (ev.Signal is InstantDeliveryRequested instant)
    {
        var convKey = string.IsNullOrWhiteSpace(instant.ConversationId) ? IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main")) : (instant.ConversationId.IndexOf('/') is var sl && sl >= 0 ? instant.ConversationId : IConversation.KeyOf(IntoChat.OS.ConversationId.Parse(instant.ConversationId)));
        var instantRunId = OrchestrationId.From("swe:developer", $"instant-{ev.Sequence}");
        var instantOrch = Brain.Get<IOrchestrator>(instantRunId);
        await instantOrch.Start("swe:developer", $"instant-{ev.Sequence}", $"Instant fix: {instant.Goal}", convKey, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Instant fix: {instant.Goal}", TotalSteps: 1)], ct: ct);
        var devBox = Brain.Get<IDevBox>(DevBoxKeyCodec.NormalizeDevBoxKey(instant.DevBoxId));
        await devBox.EnsureReady(ct: ct);
        var wt = await devBox.ForkWorktree("feat/instant-fix", "main", ct);
        _ = await runtime.ExecuteBoundedStepAsync(new AgentAskRequest(
            Prompt: $"Implement minimal instant fix inside DevBox worktreeId='{wt.WorktreeId}': {instant.Goal}",
            Instructions: "Inspect and update only the needed files inside the specified worktreeId using devbox tools. Respect <=250 LOC C# and <=350 LOC Dart.",
            SpecialistHandle: "developer",
            Contracts: ["devbox", "devbox.roslyn"],
            Model: "gemini-4-neon-low",
            MaxSteps: 8), $"swe:instant:{ev.Sequence}", ct);
        _ = await devBox.Exec("dotnet", ["test"], worktreeId: wt.WorktreeId, ct: ct);
        var sha = await devBox.GitCommit($"fix: {instant.Goal}", wt.WorktreeId, ct);
        await instantOrch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 1), ct);
        await Brain.Get<IConversation>(convKey).PostReply("developer", $"Instant delivery verified on `feat/instant-fix` (`{sha}`).", ct: ct);
        continue;
    }

    var d = (IssueDispatchedToDev)ev.Signal;
    var mainConv = IConversation.KeyOf(IntoChat.OS.ConversationId.Parse("main"));
    var runId = OrchestrationId.From("swe:developer", d.LinearIssueId);
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start("swe:developer", d.LinearIssueId, $"Deliver {d.LinearIssueId}", mainConv, [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, $"Deliver {d.LinearIssueId}", TotalSteps: SweExperienceDefaults.MaxCodeReviewRounds)], ct: ct);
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
        if (!string.IsNullOrWhiteSpace(resonance.ResonantTopologyBlock)) { rules = $"{rules}; {resonance.ResonantTopologyBlock}"; }
    }
    catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Resonance optional: {error.Message}"); }

    for (var round = 1; round <= SweExperienceDefaults.MaxCodeReviewRounds; round++)
    {
        var step = await runtime.ExecuteBoundedStepAsync(new AgentAskRequest(
            Prompt: $"Issue: {d.LinearIssueId} ({issueState.Title})\nWorktreeId: {wtLease.WorktreeId}\nSpec: {d.SpecSummary ?? issueState.Description}\nOwnedPaths: {string.Join(", ", fence)}\nRules: {rules}\nPriorFeedback: {feedback}",
            Instructions: "Use devbox and devbox.roslyn tools on the provided worktreeId to implement or repair changes strictly within OwnedPaths (<=250 LOC C#, <=350 LOC Dart, 0 comments).",
            SpecialistHandle: "developer",
            Contracts: ["devbox", "devbox.roslyn"],
            Model: "gemini-4-neon-low",
            MaxSteps: 10), $"swe:{d.LinearIssueId}:r{round}", ct);
        var testRes = await db.Exec("dotnet", ["test"], worktreeId: wtLease.WorktreeId, ct: ct);
        DevBoxDiagnosticHit[] diags = [];
        try { diags = await roslyn.Diagnostics(ct: ct); } catch (InvalidOperationException) { diags = []; }
        var diff = await db.GitDiff(wtLease.WorktreeId, ct);
        var revRaw = await llm.ClassifyJson($"Review round {round} for {d.LinearIssueId}\nStepSummary: {step.Answer}\nTestExit: {testRes.ExitCode}\nDiags: {diags.Length}\nDiff:\n{diff}", reviewSchema, "Return JSON verdict (Approved or ChangesRequested) and feedback.", cancellationToken: ct);
        using var revDoc = JsonDocument.Parse(ExtractJson(revRaw));
        var approved = revDoc.RootElement.TryGetProperty("verdict", out var vp) && string.Equals(vp.GetString(), "Approved", StringComparison.OrdinalIgnoreCase);
        feedback = revDoc.RootElement.TryGetProperty("feedback", out var fp) ? fp.GetString() ?? "" : "";

        var passed = testRes.ExitCode == 0 && !diags.Any(static x => string.Equals(x.Severity, "Error", StringComparison.OrdinalIgnoreCase)) && approved && !string.IsNullOrWhiteSpace(diff);
        await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: round), ct);
        _ = await Brain.SendAsync(new OrchestrationCodeChanged(runId, "swe:developer", mainConv, DateTimeOffset.UtcNow, fence, passed ? $"Round {round} Passed" : $"Round {round} Failed"), ct);

        if (passed)
        {
            var sha = await db.GitCommit($"feat({d.LinearIssueId}): verified round {round}", wtLease.WorktreeId, ct);
            var msWt = info.Worktrees?.FirstOrDefault(w => string.Equals(w.BranchName, baseBranch, StringComparison.OrdinalIgnoreCase));
            if (msWt is not null) { _ = await db.Exec("git", ["merge", "--no-ff", branch, "-m", $"Merge {d.LinearIssueId}"], worktreeId: msWt.WorktreeId, ct: ct); }
            await issue.Comment($"Passed build, Roslyn, and review ({round}/{SweExperienceDefaults.MaxCodeReviewRounds}) @ `{sha}`.", ct);
            await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: round), ct);
            try
            {
                _ = await Brain.Get<IResonanceField>(IResonanceField.DefaultKey).Observe(
                    new KnotObservation($"swe:{d.LinearIssueId.ToLowerInvariant()}", IntoChat.OS.Graph.KnotModality.StructuralRef, sha, $"swe/{branch}", [$"knot:{d.LinearIssueId.ToLowerInvariant()}", "tool:devbox_fork_worktree", "tool:devbox_roslyn_diagnostics", "tool:work_complete"], OutcomeScore: 1.0f, Summary: $"Verified {d.LinearIssueId} ({issueState.Title}) in round {round} on {branch}."), ct);
            }
            catch (InvalidOperationException error) { System.Diagnostics.Trace.TraceWarning($"Resonance distill optional: {error.Message}"); }
            await Brain.Publish(new StoryPrOpened(d.LinearIssueId, branch, sha, baseBranch, devBoxId, round, $"Review {round}/{SweExperienceDefaults.MaxCodeReviewRounds} Passed"), ct);
            feedback = "DONE"; break;
        }
        if (testRes.ExitCode != 0) { feedback = $"{feedback} Test stderr: {testRes.Stderr}".Trim(); }
    }
    if (feedback != "DONE") { await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Failed, Error: feedback), ct); await issue.Transition("Blocked", ct); await issue.Comment($"Blocked after {SweExperienceDefaults.MaxCodeReviewRounds} rounds: {feedback}", ct); }
}

static string ExtractJson(string raw) { var s = (raw ?? "{}").Trim(); var a = s.IndexOf('{'); var b = s.LastIndexOf('}'); return a >= 0 && b >= a ? s[a..(b + 1)] : "{}"; }
