using Hanzhad.Software.DevTools.Contracts;
using System.Collections;
using System.Diagnostics;
using Orleans.Runtime;

namespace Hanzhad.Software.DevTools.Internal;

[GenerateSerializer]
internal sealed class DevContainerPoolState
{
    [Id(0)] public Dictionary<string, DevContainerLease> ActiveLeases { get; set; } = new(StringComparer.Ordinal);
    [Id(1)] public List<string> FreeSlots { get; set; } = ["warm-slot-1"];
    [Id(2)] public int NextSlotNumber { get; set; } = 2;
}

[GenerateSerializer]
internal sealed class CiRunnerPoolState
{
    [Id(0)] public int RunsTriggered { get; set; }
}

internal interface IDevContainerEnvironmentProvider
{
    IReadOnlyDictionary<string, string> GetEnvironmentVariables();
}

[GrainType(IDevContainerPool.TypeName)]
internal sealed class DevContainerPool(
    [PersistentState("devtools-devcontainers", "brain-state")] IPersistentState<DevContainerPoolState> state,
    IDevContainerEnvironmentProvider? environmentProvider = null)
    : Neuron<DevContainerPoolState>(state), IDevContainerPool
{
    private static readonly string[] SensitiveKeyMarkers =
    [
        "SECRET", "TOKEN", "KEY", "PASSWORD", "CREDENTIAL", "AUTH", "COOKIE",
    ];

    public async Task<DevContainerLease> AcquireWarmSlotAsync(string workspaceRoot, string? branch = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        var fullRoot = Path.GetFullPath(workspaceRoot);
        string slotId;
        if (State.FreeSlots.Count > 0)
        {
            slotId = State.FreeSlots[0];
            State.FreeSlots.RemoveAt(0);
        }
        else
        {
            slotId = $"warm-slot-{State.NextSlotNumber++}";
        }

        var lease = new DevContainerLease(slotId, fullRoot, branch, DevContainerBackend.OsNativeWorktree);
        State.ActiveLeases[slotId] = lease;
        await Store(State);
        return lease;
    }

    public async Task<DevContainerExecResult> ExecAsync(string slotId, string[] command, string? workdir = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slotId);
        if (command is null || command.Length == 0)
        {
            throw new ArgumentException("Command must contain at least an executable.", nameof(command));
        }

        if (!State.ActiveLeases.TryGetValue(slotId, out var lease))
        {
            throw new InvalidOperationException($"Unknown or released DevContainer slot '{slotId}'.");
        }

        var resolvedWorkdir = ResolveConfinedWorkdir(lease.WorkspaceRoot, workdir);
        var psi = new ProcessStartInfo
        {
            FileName = command[0],
            WorkingDirectory = resolvedWorkdir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        for (var i = 1; i < command.Length; i++)
        {
            psi.ArgumentList.Add(command[i]);
        }

        psi.Environment.Clear();
        if (environmentProvider is not null)
        {
            foreach (var (key, val) in environmentProvider.GetEnvironmentVariables())
            {
                if (IsSensitiveKey(key))
                {
                    continue;
                }

                psi.Environment[key] = val;
            }
        }
        else
        {
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is not string key || entry.Value is not string val)
                {
                    continue;
                }

                if (IsSensitiveKey(key))
                {
                    continue;
                }

                psi.Environment[key] = val;
            }
        }

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start process '{command[0]}'.");

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);

        return new DevContainerExecResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    public async Task ReleaseSlotAsync(string slotId, CancellationToken ct = default)
    {
        if (State.ActiveLeases.Remove(slotId) && !State.FreeSlots.Contains(slotId))
        {
            State.FreeSlots.Add(slotId);
            await Store(State);
        }
    }

    public Task<DevContainerLease?> CurrentLeaseAsync(string slotId, CancellationToken ct = default)
        => Task.FromResult(State.ActiveLeases.TryGetValue(slotId, out var lease) ? lease : null);

    private static string ResolveConfinedWorkdir(string workspaceRoot, string? workdir)
    {
        var fullRoot = Path.GetFullPath(workspaceRoot);
        var candidate = string.IsNullOrWhiteSpace(workdir)
            ? fullRoot
            : Path.GetFullPath(Path.IsPathRooted(workdir) ? workdir : Path.Combine(fullRoot, workdir));

        var rootWithSep = fullRoot.EndsWith(Path.DirectorySeparatorChar)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(candidate, fullRoot, comparison) && !candidate.StartsWith(rootWithSep, comparison))
        {
            throw new UnauthorizedAccessException($"Workdir '{workdir}' escapes workspace root '{fullRoot}'.");
        }

        return candidate;
    }

    private static bool IsSensitiveKey(string key)
    {
        foreach (var marker in SensitiveKeyMarkers)
        {
            if (key.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

[GrainType(ICiRunnerPool.TypeName)]
internal sealed class CiRunnerPool(
    [PersistentState("devtools-ci-runners", "brain-state")] IPersistentState<CiRunnerPoolState> state,
    CiRunnerHttpClient client)
    : Neuron<CiRunnerPoolState>(state), ICiRunnerPool
{
    public async Task<string> TriggerRunAsync(string workflow, string branch, CancellationToken ct = default)
    {
        var runId = await client.TriggerWorkflowAsync(workflow, branch, ct);
        State.RunsTriggered++;
        await Store(State);
        return runId;
    }
}
