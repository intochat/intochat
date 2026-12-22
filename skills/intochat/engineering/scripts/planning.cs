using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.Flutter.Conversations;

const string planSchema = """{"type":"object","properties":{"tasks":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string"},"title":{"type":"string"},"ownedPaths":{"type":"array","items":{"type":"string"}}}}}}}""";

await foreach (var ev in Brain.On<ExperienceRequestRouted>(ct: ct))
{
    var req = ev.Signal;
    var target = req.ExperienceId?.Trim().TrimStart('@').ToLowerInvariant();
    if (target is not ("plan" or "planning" or "engineering/plan"))
    {
        continue;
    }

    var goal = string.IsNullOrWhiteSpace(req.Text) ? "Decompose engineering task" : req.Text.Trim();
    var convKey = IConversation.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"plan-{ev.Sequence}" : req.EntryId.Value;
    var runId = OrchestrationId.From("engineering:plan", runKey);
    var raw = await Brain.Get<ILLM>().ClassifyJson(
        $"Decompose into disjoint owned-path tasks: {goal}",
        planSchema,
        "Return 2-4 disjoint tasks with id, title, and non-overlapping ownedPaths.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    var specs = ParseTaskSpecs(raw, goal);
    var allSpecs = new OrchestrationTaskSpec[] { new("approve", "Approve execution plan", Role: "owner", TotalSteps: 1) }.Concat(specs).ToArray();
    var orch = Brain.Get<IOrchestrator>(runId);
    await orch.Start("engineering:plan", runKey, $"Plan: {goal}", convKey, allSpecs, ct: ct);
    await orch.UpdateTask(new("approve", TaskPhase.Blocked, Question: $"Approve {specs.Length} disjoint tasks for '{goal}'?"), ct);
    await Brain.Get<IConversation>(convKey).PostReply("plan", $"Proposed {specs.Length} disjoint task(s) for `{goal}`. Unblock `approve` to start execution.", ct: ct);

    await foreach (var steerEv in Brain.On<OrchestrationSteered>(ct: ct))
    {
        if (!string.Equals(steerEv.Signal.OrchestrationId, runId.Value, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (steerEv.Signal.Steer.Action == SteerAction.Cancel)
        {
            await orch.UpdateTask(new("approve", TaskPhase.Cancelled), ct);
            break;
        }

        if (steerEv.Signal.Steer.Action == SteerAction.Unblock)
        {
            await orch.UpdateTask(new("approve", TaskPhase.Completed, DoneSteps: 1, Summary: "Approved"), ct);
            foreach (var task in specs)
            {
                await orch.UpdateTask(new(task.Id, TaskPhase.Running), ct);
            }
            break;
        }
    }
}

static OrchestrationTaskSpec[] ParseTaskSpecs(string raw, string goal)
{
    var s = (raw ?? "{}").Trim();
    var a = s.IndexOf('{');
    var b = s.LastIndexOf('}');
    using var doc = JsonDocument.Parse(a >= 0 && b >= a ? s[a..(b + 1)] : "{}");
    var list = new List<OrchestrationTaskSpec>();
    if (doc.RootElement.TryGetProperty("tasks", out var arr) && arr.ValueKind == JsonValueKind.Array)
    {
        foreach (var item in arr.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var ip) && !string.IsNullOrWhiteSpace(ip.GetString()) ? ip.GetString()!.Trim() : $"task-{list.Count + 1}";
            var title = item.TryGetProperty("title", out var tp) && !string.IsNullOrWhiteSpace(tp.GetString()) ? tp.GetString()!.Trim() : goal;
            var paths = item.TryGetProperty("ownedPaths", out var pp) && pp.ValueKind == JsonValueKind.Array
                ? pp.EnumerateArray().Select(static x => x.GetString() ?? "").Where(static p => !string.IsNullOrWhiteSpace(p)).ToArray()
                : ["src/"];
            list.Add(new OrchestrationTaskSpec(id, title, Role: "worker", DependsOn: ["approve"], OwnedPaths: paths, IsolatedWorktree: true, TotalSteps: 1));
        }
    }
    return list.Count > 0 ? [.. list] : [new OrchestrationTaskSpec("impl-1", goal, Role: "worker", DependsOn: ["approve"], OwnedPaths: ["src/"], IsolatedWorktree: true, TotalSteps: 1)];
}
