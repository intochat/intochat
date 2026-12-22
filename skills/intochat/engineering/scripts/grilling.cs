using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Passenger;

string[] lenses = ["architecture", "codebase", "simplicity", "readiness", "inventive"];

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("grill" or "grilling" or "engineering/grill"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Critique current plan" : req.Text.Trim();
    var convKey = IConversation.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"grill-{ev.Cause}" : req.EntryId.Value;
    var runId = OrchestrationId.From("engineering:grill", runKey);
    var orch = Brain.Get<IOrchestrator>(runId);
    var specs = lenses.Select(static l => new OrchestrationTaskSpec(l, $"Grill ({l})", Role: l, TotalSteps: 1)).ToArray();
    await orch.Start("engineering:grill", runKey, $"Grill: {goal}", convKey, specs, ct: ct);

    var queryJson = JsonSerializer.Serialize(new Dictionary<string, object?> { ["query"] = goal, ["limit"] = 12 });
    var symbolRes = await Brain.Get<IPassengerIde>().RunTool("find_symbol", queryJson, ct);
    var symbols = symbolRes.IsError ? "none" : symbolRes.Text;
    var llm = Brain.Get<ILLM>();

    var tasks = lenses.Select(async lens =>
    {
        await orch.UpdateTask(new(lens, TaskPhase.Running, DoneSteps: 0), ct);
        var critique = await llm.Ask(
            $"Lens: {lens}\nGoal: {goal}\nSymbols: {symbols}\nIdentify concrete risks, gaps, or simplifications from the {lens} perspective.",
            $"You are the {lens} critic. Cite grounded symbols and keep findings sharp.",
            new ModelSelection("gemini-4-neon-low"),
            ct);
        var cause = await Brain.SendAsync(new OrchestrationCodeChanged(runId, $"engineering:grill:{lens}", convKey, DateTimeOffset.UtcNow, [], $"Grill {lens}"), ct);
        var grounded = !string.IsNullOrWhiteSpace(critique) && critique.Length > 20;
        await Brain.LearnAsync(cause, grounded ? Outcome.Success : new Outcome(-0.4f), ct);
        await orch.UpdateTask(new(lens, TaskPhase.Completed, DoneSteps: 1, CauseId: cause.ToString(), Summary: critique), ct);
        return $"### {lens}\n{critique}";
    }).ToArray();

    var critiques = await Task.WhenAll(tasks);
    var merged = await llm.Ask(
        $"Deduplicate and prioritize these 5 critiques for '{goal}':\n\n{string.Join("\n\n", critiques)}",
        "Produce a crisp deduplicated critique with top blockers and concrete next steps.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    await Brain.Get<IConversation>(convKey).PostReply("grill", merged, ct: ct);
}
