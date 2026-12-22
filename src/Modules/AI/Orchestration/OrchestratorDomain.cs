namespace IntoChat.OS.Modules.AI;

internal static class OrchestratorDomain
{
    public const int MaxIndexEntries = 64;

    public static Orchestration Create(
        string id,
        string owner,
        string key,
        string title,
        string conversationKey,
        OrchestrationTaskSpec[]? specs,
        string? parentId,
        DateTimeOffset now)
    {
        var normalized = NormalizeSpecs(title, specs);
        ValidateGraph(normalized);
        var tasks = normalized.Select(s => ToTask(s, now)).ToArray();
        var phase = ComputePhase(tasks);
        return new Orchestration(
            id, owner.Trim(), key.Trim(), title.Trim(), conversationKey.Trim(),
            phase, tasks, now, parentId, 0, null, IsTerminal(phase) ? now : null);
    }

    public static Orchestration ApplyPatch(Orchestration current, OrchestrationTaskPatch patch, DateTimeOffset now)
    {
        var idx = Array.FindIndex(current.Tasks, t => string.Equals(t.Id, patch.TaskId, StringComparison.Ordinal));
        if (idx < 0) { throw new ArgumentException($"Task '{patch.TaskId}' not found.", nameof(patch)); }

        var tasks = (OrchestrationTask[])current.Tasks.Clone();
        tasks[idx] = PatchTask(tasks[idx], patch, now);
        PromoteReadyTasks(tasks, now);
        return FinalizeAggregate(current, tasks, now);
    }

    public static Orchestration ApplySteer(Orchestration current, OrchestrationSteer steer, DateTimeOffset now)
    {
        if (steer.Action == SteerAction.Prioritize)
        {
            return current with { Priority = steer.Priority ?? (current.Priority + 1) };
        }

        var tasks = (OrchestrationTask[])current.Tasks.Clone();
        for (var i = 0; i < tasks.Length; i++)
        {
            if (steer.TaskId is not null && !string.Equals(tasks[i].Id, steer.TaskId, StringComparison.Ordinal))
            {
                continue;
            }
            tasks[i] = SteerTask(tasks[i], steer, now);
        }

        PromoteReadyTasks(tasks, now);
        return FinalizeAggregate(current, tasks, now);
    }

    public static TaskPhase ComputePhase(OrchestrationTask[] tasks)
    {
        if (tasks.Length == 0) { return TaskPhase.Completed; }
        if (Array.Exists(tasks, static t => t.Phase == TaskPhase.Failed)) { return TaskPhase.Failed; }
        if (Array.TrueForAll(tasks, static t => t.Phase == TaskPhase.Completed)) { return TaskPhase.Completed; }
        if (Array.Exists(tasks, static t => t.Phase == TaskPhase.Cancelled) && !Array.Exists(tasks, static t => t.IsActive))
        {
            return TaskPhase.Cancelled;
        }
        if (Array.Exists(tasks, static t => t.Phase == TaskPhase.Blocked)) { return TaskPhase.Blocked; }
        if (Array.Exists(tasks, static t => t.Phase == TaskPhase.Paused) && !Array.Exists(tasks, static t => t.Phase == TaskPhase.Running))
        {
            return TaskPhase.Paused;
        }
        return TaskPhase.Running;
    }

    private static OrchestrationTaskSpec[] NormalizeSpecs(string title, OrchestrationTaskSpec[]? specs)
        => specs is { Length: > 0 } ? specs : [new OrchestrationTaskSpec(IOrchestrator.MainTaskId, title, TotalSteps: 1)];

    private static OrchestrationTask ToTask(OrchestrationTaskSpec spec, DateTimeOffset now)
    {
        var deps = spec.DependsOn ?? [];
        var paths = spec.OwnedPaths ?? [];
        var ready = deps.Length == 0;
        return new OrchestrationTask(
            spec.Id.Trim(), spec.Title.Trim(), spec.Role,
            ready ? TaskPhase.Running : TaskPhase.Queued,
            0, Math.Max(1, spec.TotalSteps), spec.Model, deps, paths,
            StartedAt: ready ? now : null);
    }

    private static OrchestrationTask PatchTask(OrchestrationTask task, OrchestrationTaskPatch patch, DateTimeOffset now)
    {
        var done = patch.DoneSteps ?? (patch.Phase == TaskPhase.Completed ? task.TotalSteps : task.DoneSteps);
        DateTimeOffset? started = task.StartedAt ?? (patch.Phase == TaskPhase.Running ? now : null);
        DateTimeOffset? finished = IsTerminal(patch.Phase) ? (task.FinishedAt ?? now) : null;
        return task with
        {
            Phase = patch.Phase,
            DoneSteps = Math.Max(0, done),
            Summary = patch.Summary ?? task.Summary,
            CauseId = patch.CauseId ?? task.CauseId,
            WorktreeId = patch.WorktreeId ?? task.WorktreeId,
            Question = patch.Phase == TaskPhase.Blocked ? (patch.Question ?? task.Question) : null,
            Error = patch.Error ?? task.Error,
            StartedAt = started,
            FinishedAt = finished,
        };
    }

    private static OrchestrationTask SteerTask(OrchestrationTask task, OrchestrationSteer steer, DateTimeOffset now)
        => steer.Action switch
        {
            SteerAction.Pause when task.Phase is TaskPhase.Running or TaskPhase.Queued or TaskPhase.Blocked => task with { Phase = TaskPhase.Paused },
            SteerAction.Resume when task.Phase == TaskPhase.Paused => task with
            {
                Phase = string.IsNullOrWhiteSpace(task.Question) ? TaskPhase.Running : TaskPhase.Blocked,
                StartedAt = task.StartedAt ?? now,
            },
            SteerAction.Unblock when task.Phase == TaskPhase.Blocked => task with
            {
                Phase = TaskPhase.Running,
                Question = null,
                Summary = string.IsNullOrWhiteSpace(steer.Input) ? task.Summary : steer.Input.Trim(),
                StartedAt = task.StartedAt ?? now,
            },
            SteerAction.Cancel when !task.IsTerminal => task with
            {
                Phase = TaskPhase.Cancelled,
                Error = string.IsNullOrWhiteSpace(steer.Input) ? "Cancelled" : steer.Input.Trim(),
                FinishedAt = now,
            },
            _ => task,
        };

    private static void PromoteReadyTasks(OrchestrationTask[] tasks, DateTimeOffset now)
    {
        var completed = new HashSet<string>(
            tasks.Where(static t => t.Phase == TaskPhase.Completed).Select(static t => t.Id),
            StringComparer.Ordinal);
        for (var i = 0; i < tasks.Length; i++)
        {
            if (tasks[i].Phase == TaskPhase.Queued && tasks[i].DependsOn.All(completed.Contains))
            {
                tasks[i] = tasks[i] with { Phase = TaskPhase.Running, StartedAt = tasks[i].StartedAt ?? now };
            }
        }
    }

    private static Orchestration FinalizeAggregate(Orchestration current, OrchestrationTask[] tasks, DateTimeOffset now)
    {
        var phase = ComputePhase(tasks);
        var error = tasks.FirstOrDefault(static t => t.Phase is TaskPhase.Failed or TaskPhase.Cancelled && !string.IsNullOrWhiteSpace(t.Error))?.Error ?? current.Error;
        return current with { Phase = phase, Tasks = tasks, Error = error, FinishedAt = IsTerminal(phase) ? (current.FinishedAt ?? now) : null };
    }

    private static bool IsTerminal(TaskPhase phase)
        => phase is TaskPhase.Completed or TaskPhase.Failed or TaskPhase.Cancelled;

    private static void ValidateGraph(OrchestrationTaskSpec[] specs)
    {
        var map = new Dictionary<string, OrchestrationTaskSpec>(StringComparer.Ordinal);
        foreach (var s in specs)
        {
            if (string.IsNullOrWhiteSpace(s.Id) || !map.TryAdd(s.Id.Trim(), s))
            {
                throw new ArgumentException($"Invalid or duplicate task id '{s.Id}'.", nameof(specs));
            }
        }

        var reachable = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var id in map.Keys) { reachable[id] = ComputeReachable(id, map, []); }
        ValidateDisjointPaths(specs, reachable);
    }

    private static HashSet<string> ComputeReachable(string id, Dictionary<string, OrchestrationTaskSpec> map, HashSet<string> visiting)
    {
        if (!visiting.Add(id)) { throw new ArgumentException($"Cycle detected at task '{id}'."); }
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dep in map[id].DependsOn ?? [])
        {
            if (!map.ContainsKey(dep)) { throw new ArgumentException($"Unknown dependency '{dep}' in task '{id}'."); }
            set.Add(dep);
            set.UnionWith(ComputeReachable(dep, map, visiting));
        }
        visiting.Remove(id);
        return set;
    }

    private static void ValidateDisjointPaths(OrchestrationTaskSpec[] specs, Dictionary<string, HashSet<string>> reachable)
    {
        for (var i = 0; i < specs.Length; i++)
        {
            for (var j = i + 1; j < specs.Length; j++)
            {
                if (reachable[specs[i].Id].Contains(specs[j].Id) || reachable[specs[j].Id].Contains(specs[i].Id)) { continue; }
                if (PathsOverlap(specs[i].OwnedPaths, specs[j].OwnedPaths))
                {
                    throw new ArgumentException($"Concurrent tasks '{specs[i].Id}' and '{specs[j].Id}' have overlapping OwnedPaths.");
                }
            }
        }
    }

    private static bool PathsOverlap(string[]? a, string[]? b)
    {
        if (a is not { Length: > 0 } || b is not { Length: > 0 }) { return false; }
        foreach (var left in a)
        {
            var nl = NormalizePath(left);
            foreach (var right in b)
            {
                var nr = NormalizePath(right);
                if (nl.Equals(nr, StringComparison.OrdinalIgnoreCase)
                    || nl.StartsWith(nr + "/", StringComparison.OrdinalIgnoreCase)
                    || nr.StartsWith(nl + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static string NormalizePath(string path) => path.Trim().Replace('\\', '/').Trim('/');
}
