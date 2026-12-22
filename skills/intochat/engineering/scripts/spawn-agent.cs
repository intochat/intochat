using IntoChat.Aspire;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Passenger;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("spawn-agent" or "implement" or "engineering/spawn-agent"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Implement requested change" : req.Text.Trim();
    var convKey = IConversation.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"agent-{ev.Cause}" : req.EntryId.Value;
    var runId = OrchestrationId.From("engineering:spawn-agent", runKey);
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start(
        "engineering:spawn-agent",
        runKey,
        $"Implement: {goal}",
        convKey,
        [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, goal, Role: "worker", IsolatedWorktree: true, TotalSteps: 3)],
        ct: ct);

    var workbench = Brain.Get<IInoWorkbench>();
    var wt = await workbench.PrepareWorktree(goal, ct: ct);
    var cause = await Brain.SendAsync(new OrchestrationCodeChanged(runId, "engineering:spawn-agent", convKey, DateTimeOffset.UtcNow, [], $"Prepared worktree {wt.WorktreeId}"), ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1, CauseId: cause.ToString(), WorktreeId: wt.WorktreeId), ct);

    var step = await Brain.Get<IAgentRuntime>().ExecuteBoundedStepAsync(
        new AgentAskRequest(
            Prompt: $"WorktreeId: {wt.WorktreeId}\nGoal: {goal}",
            Instructions: "Implement the goal strictly inside the provided worktreeId using ino.workbench and passenger.ide tools.",
            SpecialistHandle: "engineering",
            Contracts: ["ino.workbench", "passenger.ide"],
            Model: "gemini-4-neon-low",
            MaxSteps: 10),
        $"eng:{runKey}",
        ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 2, CauseId: cause.ToString(), WorktreeId: wt.WorktreeId), ct);

    _ = await Brain.Get<IPassengerIde>().Open(wt.WorktreePath, ct);
    var buildRes = await workbench.RunCommand("dotnet", ["build", "-c", "Release"], worktreeId: wt.WorktreeId, ct: ct);
    var telemetry = await Brain.Get<IAspire>(IAspire.KeyPattern).TelemetrySnapshot("os", 100);
    var passed = buildRes.ExitCode == 0 && telemetry.ErrorSpanCount == 0 && telemetry.ErrorLogCount == 0;

    await Brain.LearnAsync(cause, passed ? Outcome.Success : Outcome.Failure, ct);
    var summary = $"Worktree `{wt.WorktreeId}`: buildExit={buildRes.ExitCode}, OTel errors={telemetry.ErrorSpanCount}/{telemetry.ErrorLogCount}. {step.Answer}";
    await orch.UpdateTask(
        new(
            IOrchestrator.MainTaskId,
            passed ? TaskPhase.Completed : TaskPhase.Failed,
            DoneSteps: 3,
            Summary: summary,
            CauseId: cause.ToString(),
            WorktreeId: wt.WorktreeId,
            Error: passed ? null : summary),
        ct);
    await Brain.Get<IConversation>(convKey).PostReply("spawn-agent", summary, ct: ct);
}
