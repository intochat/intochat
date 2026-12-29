using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Tools;
using IntoChat.Software.Tasks.Contracts;
using Orleans;

namespace IntoChat.Software.Tasks.Internal;

internal sealed class TasksToolContributor(
    IGrainFactory grains,
    INeuronProxies? neuronProxies = null) : ISoftwareToolContributor
{
    public IReadOnlyList<SoftwareToolDescriptor> DescribeTools() =>
    [
        new SoftwareToolDescriptor(
            "tasks_list",
            "List tasks on the user's IntoChat Tasks board (optionally filtered by status: Queued, InProgress, NeedsYou, Waiting, Completed, Failed).",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"status":{"type":"string"}}}"""),
        new SoftwareToolDescriptor(
            "tasks_create",
            "Create a new task on the user's IntoChat Tasks board.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"title":{"type":"string"},"description":{"type":"string"},"tag":{"type":"string"}},"required":["title"]}"""),
        new SoftwareToolDescriptor(
            "tasks_transition",
            "Transition an existing task to a new status (Queued, InProgress, NeedsYou, Waiting, Completed, Failed).",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"taskId":{"type":"string"},"status":{"type":"string"},"summary":{"type":"string"}},"required":["taskId","status"]}"""),
        new SoftwareToolDescriptor(
            "tasks_ask",
            "Attach a structured multiple-choice question to a task so the owner can answer it.",
            RequiresApproval: false,
            ParametersSchemaJson: """{"type":"object","properties":{"taskId":{"type":"string"},"question":{"type":"string"},"options":{"type":"array","items":{"type":"string"}}},"required":["taskId","question","options"]}"""),
    ];

    public async Task<string> InvokeAsync(BrainId brain, string toolName, JsonElement arguments, CancellationToken ct = default)
    {
        var tasksId = new NeuronId(brain, ITasks.TypeName, ITasks.DefaultKey);
        var tasks = neuronProxies is not null
            ? neuronProxies.Get<ITasks>(tasksId)
            : grains.GetGrain<ITasks>(tasksId.ToString());

        switch (toolName.Trim().ToLowerInvariant())
        {
            case "tasks_list":
                {
                    Contracts.TaskStatus? filter = null;
                    if (arguments.TryGetProperty("status", out var st)
                        && st.ValueKind == JsonValueKind.String
                        && Enum.TryParse<Contracts.TaskStatus>(st.GetString(), ignoreCase: true, out var parsed))
                    {
                        filter = parsed;
                    }

                    var list = await tasks.ListAsync(filter, ct);
                    return list.Length == 0
                        ? "No tasks found."
                        : string.Join("\n", list.Select(static t => $"- [{t.Status}] {t.TaskId}: {t.Title} ({t.Tag})"));
                }

            case "tasks_create":
                {
                    var title = arguments.TryGetProperty("title", out var t) ? t.GetString()?.Trim() : null;
                    if (string.IsNullOrWhiteSpace(title)) { return "Missing required parameter 'title'."; }
                    var desc = arguments.TryGetProperty("description", out var d) ? d.GetString() ?? string.Empty : string.Empty;
                    var tag = arguments.TryGetProperty("tag", out var g) ? g.GetString() ?? "Task" : "Task";
                    var created = await tasks.CreateAsync(title, desc, tag, ct);
                    return $"Created task '{created.TaskId}': {created.Title} [{created.Status}].";
                }

            case "tasks_transition":
                {
                    var taskId = arguments.TryGetProperty("taskId", out var id) ? id.GetString()?.Trim() : null;
                    var statusRaw = arguments.TryGetProperty("status", out var s) ? s.GetString()?.Trim() : null;
                    if (string.IsNullOrWhiteSpace(taskId) || !Enum.TryParse<Contracts.TaskStatus>(statusRaw, ignoreCase: true, out var nextStatus))
                    {
                        return "Missing or invalid 'taskId' or 'status'.";
                    }

                    var summary = arguments.TryGetProperty("summary", out var sum) ? sum.GetString() : null;
                    var updated = await tasks.TransitionAsync(taskId, nextStatus, summary, ct);
                    return $"Task '{updated.TaskId}' transitioned to {updated.Status}.";
                }

            case "tasks_ask":
                {
                    var taskId = arguments.TryGetProperty("taskId", out var id) ? id.GetString()?.Trim() : null;
                    var question = arguments.TryGetProperty("question", out var q) ? q.GetString()?.Trim() : null;
                    if (string.IsNullOrWhiteSpace(taskId) || string.IsNullOrWhiteSpace(question))
                    {
                        return "Missing required parameter 'taskId' or 'question'.";
                    }

                    var options = arguments.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array
                        ? opts.EnumerateArray().Select(static o => o.GetString() ?? string.Empty).Where(static o => o.Length > 0).ToArray()
                        : ["Approve", "Decline"];
                    var updated = await tasks.AskAsync(taskId, new TaskAskPrompt(question, options), ct);
                    return $"Task '{updated.TaskId}' is now awaiting owner input: {question}";
                }

            default:
                return $"Unknown tasks tool '{toolName}'.";
        }
    }
}
