using System.Text.Json;
using IntoChat.Chat;
using IntoChat.Sdk.Wire;
using IntoChat.Signals;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Passenger;

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("engineering" or "intochat/engineering" or "brainstorm" or "brainstorming"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Explore architecture options" : req.Text.Trim();
    var convKey = ChatDefaults.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"brainstorm-{ev.Cause}" : req.EntryId.Value;
    var runId = WorkUpdated.IdFor("engineering:brainstorm", runKey);
    var title = $"Brainstorm: {goal}";
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:brainstorm", title, WorkStatus.Running, 0, 2), ct);

    var queryJson = JsonSerializer.Serialize(new Dictionary<string, object?> { ["query"] = goal, ["limit"] = 12 });
    var symbolRes = await Brain.Get<IPassengerIde>().RunTool("find_symbol", queryJson, ct);
    var symbols = symbolRes.IsError ? "none" : symbolRes.Text;
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:brainstorm", title, WorkStatus.Running, 1, 2, "Grounded symbols via Passenger IDE"), ct);

    var brief = await Brain.Get<ILLM>().Ask(
        $"Goal: {goal}\nGrounded symbols: {symbols}\nProduce 3 concise architecture options with trade-offs and a clear recommendation.",
        "You are a senior systems architect. Be concrete, grounded in the codebase symbols, and concise.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    var cause = await Brain.SendAsync(new OrchestrationCodeChanged(runId, "engineering:brainstorm", convKey, DateTimeOffset.UtcNow, [], $"Brainstormed options for {goal}"), ct);
    await Brain.LearnAsync(cause, string.IsNullOrWhiteSpace(brief) ? new Outcome(-0.4f) : Outcome.Success, ct);
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:brainstorm", title, WorkStatus.Completed, 2, 2, brief), ct);
    await Brain.SendAsync(new PostChatAssistantReply(convKey, "engineering", brief), ct);
}
