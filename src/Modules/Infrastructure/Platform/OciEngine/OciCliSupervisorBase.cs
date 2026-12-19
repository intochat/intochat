using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Host.OciEngine;

public abstract class OciCliSupervisorBase : IOciEngineSupervisor
{
    protected IProcessRunner Processes { get; }

    protected OciCliSupervisorBase(IProcessRunner? processes)
    {
        Processes = processes ?? new SystemProcessRunner();
    }

    public abstract OciEnginePosture Posture { get; }

    public abstract ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default);

    public async ValueTask<OciEngineStatus> EnsureStartedAsync(CancellationToken ct = default)
    {
        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        return current.Running ? current : await StartEngineAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask StopIfIdleAsync(CancellationToken ct = default)
    {
        if (!CanStopWhenIdle())
        {
            return;
        }

        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        if (!current.Running || current.ActiveContainers > 0)
        {
            return;
        }

        await StopIdleEngineAsync(ct).ConfigureAwait(false);
    }

    protected virtual bool CanStopWhenIdle() => true;

    protected abstract ValueTask<OciEngineStatus> StartEngineAsync(CancellationToken ct);

    protected abstract ValueTask StopIdleEngineAsync(CancellationToken ct);

    protected async ValueTask<(bool Reachable, int Count)> ProbeDockerContainersAsync(
        string dockerHostUri,
        CancellationToken ct)
    {
        try
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["DOCKER_HOST"] = dockerHostUri };
            var res = await Processes.RunAsync("docker", ["ps", "-q"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
            if (res.ExitCode != 0)
            {
                return (false, 0);
            }

            var count = string.IsNullOrWhiteSpace(res.Output)
                ? 0
                : res.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
            return (true, count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, 0);
        }
    }

    protected static OciEngineStatus StoppedStatus(
        OciEnginePosture posture,
        string socketUri,
        string runtime,
        string? details)
        => new(posture, Running: false, socketUri, runtime, ActiveContainers: 0, Details: details);
}
