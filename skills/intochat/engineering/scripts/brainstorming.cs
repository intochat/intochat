using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Passenger;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("engineering" or "intochat/engineering" or "brainstorm" or "brainstorming"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Explore architecture options" : req.Text.Trim();
    var convKey = IConversation.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"brainstorm-{ev.Cause}" : req.EntryId.Value;
    var runId = OrchestrationId.From("engineering:brainstorm", runKey);
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start(
        "engineering:brainstorm",
        runKey,
        $"Brainstorm: {goal}",
        convKey,
        [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, "Synthesize options", Role: "architect", TotalSteps: 2)],
        ct: ct);

    var queryJson = JsonSerializer.Serialize(new Dictionary<string, object?> { ["query"] = goal, ["limit"] = 12 });
    var symbolRes = await Brain.Get<IPassengerIde>().RunTool("find_symbol", queryJson, ct);
    var symbols = symbolRes.IsError ? "none" : symbolRes.Text;
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Running, DoneSteps: 1, Summary: "Grounded symbols via Passenger IDE"), ct);

    var brief = await Brain.Get<ILLM>().Ask(
        $"Goal: {goal}\nGrounded symbols: {symbols}\nProduce 3 concise architecture options with trade-offs and a clear recommendation.",
        "You are a senior systems architect. Be concrete, grounded in the codebase symbols, and concise.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    var cause = await Brain.SendAsync(new OrchestrationCodeChanged(runId, "engineering:brainstorm", convKey, DateTimeOffset.UtcNow, [], $"Brainstormed options for {goal}"), ct);
    await Brain.LearnAsync(cause, string.IsNullOrWhiteSpace(brief) ? new Outcome(-0.4f) : Outcome.Success, ct);
    await orch.UpdateTask(new(IOrchestrator.MainTaskId, TaskPhase.Completed, DoneSteps: 2, CauseId: cause.ToString(), Summary: brief), ct);
    await Brain.Get<IConversation>(convKey).PostReply("engineering", brief, ct: ct);
}
