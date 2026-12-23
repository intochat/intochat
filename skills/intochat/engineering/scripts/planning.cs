using System.Text.Json;
using IntoChat.Chat;
using IntoChat.Jobs;
using IntoChat.Modules.AI;
using IntoChat.Modules.AI.Models;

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
    var convKey = ChatDefaults.KeyOf(req.Id);
    var runKey = string.IsNullOrWhiteSpace(req.EntryId.Value) ? $"plan-{ev.Cause}" : req.EntryId.Value;
    var runId = JobId.From("engineering:plan", runKey).Value;
    var raw = await Brain.Get<ILLM>().ClassifyJson(
        $"Decompose into disjoint owned-path tasks: {goal}",
        planSchema,
        "Return 2-4 disjoint tasks with id, title, and non-overlapping ownedPaths.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    var taskCount = CountTasks(raw);
    var jobs = Brain.Get<IJobTracker>();
    await jobs.Start(runId, "engineering:plan", $"Plan: {goal}", totalSteps: taskCount + 1, ct: ct);
    await jobs.WaitForInput(runId, $"Approve {taskCount} disjoint tasks for '{goal}'?", ct);
    await Brain.SendAsync(new PostChatAssistantReply(convKey, "plan", $"Proposed {taskCount} disjoint task(s) for `{goal}`. Provide input `unblock` to start execution."), ct);

    await foreach (var inputEv in Brain.On<JobInputProvided>(ct: ct))
    {
        if (!string.Equals(inputEv.Signal.JobId, runId, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (inputEv.Signal.Action.Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            break;
        }

        if (inputEv.Signal.Action.Equals("unblock", StringComparison.OrdinalIgnoreCase))
        {
            await jobs.Progress(runId, doneSteps: 1, summary: "Approved", ct: ct);
            break;
        }
    }
}

static int CountTasks(string raw)
{
    var s = (raw ?? "{}").Trim();
    var a = s.IndexOf('{');
    var b = s.LastIndexOf('}');
    using var doc = JsonDocument.Parse(a >= 0 && b >= a ? s[a..(b + 1)] : "{}");
    return doc.RootElement.TryGetProperty("tasks", out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0
        ? arr.GetArrayLength()
        : 1;
}
