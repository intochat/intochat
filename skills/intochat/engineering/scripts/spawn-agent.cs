using IntoChat.Aspire;
using IntoChat.Chat;
using IntoChat.Sdk.Wire;
using IntoChat.Signals;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Agents;
using IntoChat.Modules.Apps.DevBox;
using IntoChat.Modules.Passenger;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("spawn-agent" or "implement" or "engineering/spawn-agent"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Implement requested change" : req.Text.Trim();
    var convKey = ChatDefaults.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"agent-{ev.Cause}" : req.EntryId.Value;
    var runId = WorkUpdated.IdFor("engineering:spawn-agent", runKey);
    var title = $"Implement: {goal}";
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:spawn-agent", title, WorkStatus.Running, 0, 3), ct);

    var workbench = Brain.Get<IInoWorkbench>();
    var wt = await workbench.PrepareWorktree(goal, ct: ct);
    var cause = await Brain.SendAsync(new OrchestrationCodeChanged(runId, "engineering:spawn-agent", convKey, DateTimeOffset.UtcNow, [], $"Prepared worktree {wt.WorktreeId}"), ct);
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:spawn-agent", title, WorkStatus.Running, 1, 3, $"Worktree {wt.WorktreeId}"), ct);

    var step = await Brain.Get<IAgentAsk>($"eng:{runKey}").AskAgent(
        new AgentAskRequest(
            Prompt: $"WorktreeId: {wt.WorktreeId}\nGoal: {goal}",
            Instructions: "Implement the goal strictly inside the provided worktreeId using ino.workbench and passenger.ide tools.",
            SpecialistHandle: "engineering",
            Contracts: ["ino.workbench", "passenger.ide"],
            Model: "gemini-4-neon-low",
            MaxSteps: 10),
        ct);
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:spawn-agent", title, WorkStatus.Running, 2, 3, $"Executed in {wt.WorktreeId}"), ct);

    _ = await Brain.Get<IPassengerIde>().Open(wt.WorktreePath, ct);
    var buildRes = await workbench.RunCommand("dotnet", ["build", "-c", "Release"], worktreeId: wt.WorktreeId, ct: ct);
    var telemetry = await Brain.Get<IAspire>(IAspire.KeyPattern).TelemetrySnapshot("os", 100);
    var passed = buildRes.ExitCode == 0 && telemetry.ErrorSpanCount == 0 && telemetry.ErrorLogCount == 0;

    await Brain.LearnAsync(cause, passed ? Outcome.Success : Outcome.Failure, ct);
    var summary = $"Worktree `{wt.WorktreeId}`: buildExit={buildRes.ExitCode}, OTel errors={telemetry.ErrorSpanCount}/{telemetry.ErrorLogCount}. {step.Answer}";
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:spawn-agent", title, passed ? WorkStatus.Completed : WorkStatus.Failed, passed ? 3 : 2, 3, summary), ct);
    await Brain.SendAsync(new PostChatAssistantReply(convKey, "spawn-agent", summary), ct);
}
