using System.Text.Json;
using IntoChat.Chat;
using IntoChat.Sdk.Wire;
using IntoChat.Signals;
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
    var runId = WorkUpdated.IdFor("engineering:plan", runKey);
    var title = $"Plan: {goal}";
    var raw = await Brain.Get<ILLM>().ClassifyJson(
        $"Decompose into disjoint owned-path tasks: {goal}",
        planSchema,
        "Return 2-4 disjoint tasks with id, title, and non-overlapping ownedPaths.",
        new ModelSelection("gemini-4-neon-low"),
        ct);

    var taskCount = CountTasks(raw);
    await Brain.SendAsync(new WorkUpdated(runId, "engineering:plan", title, WorkStatus.WaitingInput, 0, taskCount + 1, $"Approve {taskCount} disjoint tasks for '{goal}'?"), ct);
    await Brain.SendAsync(new PostChatAssistantReply(convKey, "plan", $"Proposed {taskCount} disjoint task(s) for `{goal}`. Provide input `unblock` to start execution."), ct);

    await foreach (var inputEv in Brain.On<WorkInputProvided>(ct: ct))
    {
        if (!string.Equals(inputEv.Signal.WorkId, runId, StringComparison.OrdinalIgnoreCase))
        {
            continue;
        }

        if (inputEv.Signal.Action.Equals("cancel", StringComparison.OrdinalIgnoreCase))
        {
            break;
        }

        if (inputEv.Signal.Action.Equals("unblock", StringComparison.OrdinalIgnoreCase))
        {
            await Brain.SendAsync(new WorkUpdated(runId, "engineering:plan", title, WorkStatus.Running, 1, taskCount + 1, "Approved"), ct);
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
