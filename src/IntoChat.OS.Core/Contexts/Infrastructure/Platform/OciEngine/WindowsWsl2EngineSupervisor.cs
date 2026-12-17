using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.OciEngine;

/// <summary>
/// Supervises the single shared Windows WSL2 Moby <c>dockerd</c> + <c>containerd</c> engine on-demand.
/// Reuses an already-active Windows named pipe (<c>npipe:////./pipe/docker_engine</c>) or WSL2 distribution
/// Moby socket (<c>/var/run/docker.sock</c>) without ever spawning duplicate <c>dockerd</c> daemons.
/// </summary>
public sealed class WindowsWsl2EngineSupervisor : IOciEngineSupervisor
{
    public const string DefaultWindowsDockerPipeUri = "npipe:////./pipe/docker_engine";
    public const string DefaultWslDistro = "intochat-engine";
    public const string WslDockerSocketPath = "/var/run/docker.sock";

    private readonly IProcessRunner _processes;
    private readonly string _wslDistro;
    private readonly Func<bool> _windowsPipeProbe;
    private readonly ILogger _logger;

    public WindowsWsl2EngineSupervisor(
        IProcessRunner? processes = null,
        string wslDistro = DefaultWslDistro,
        Func<bool>? windowsPipeProbe = null,
        ILogger<WindowsWsl2EngineSupervisor>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wslDistro);
        _processes = processes ?? new SystemProcessRunner();
        _wslDistro = wslDistro.Trim();
        _windowsPipeProbe = windowsPipeProbe ?? (static () => OperatingSystem.IsWindows() && File.Exists(@"\\.\pipe\docker_engine"));
        _logger = (ILogger?)logger ?? NullLogger<WindowsWsl2EngineSupervisor>.Instance;
    }

    public OciEnginePosture Posture => OciEnginePosture.WindowsWsl2MobyKata;

    public async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        if (_windowsPipeProbe())
        {
            var hostContainers = await CountHostDockerContainersAsync(DefaultWindowsDockerPipeUri, ct).ConfigureAwait(false);
            return new OciEngineStatus(
                Posture: Posture,
                Running: true,
                DockerSocketUri: DefaultWindowsDockerPipeUri,
                IsolationRuntime: "wsl2-moby",
                ActiveContainers: hostContainers,
                Details: "Shared Windows docker_engine named pipe active.");
        }

        try
        {
            var probe = await _processes.RunAsync(
                "wsl.exe",
                ["-d", _wslDistro, "--", "sh", "-c", "test -S /var/run/docker.sock && docker ps -q | wc -l"],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);

            if (probe.ExitCode == 0)
            {
                _ = int.TryParse(probe.Output.Trim(), out var count);
                return new OciEngineStatus(
                    Posture: Posture,
                    Running: true,
                    DockerSocketUri: $"wsl://{_wslDistro}{WslDockerSocketPath}",
                    IsolationRuntime: "kata-wsl2",
                    ActiveContainers: Math.Max(0, count),
                    Details: $"Shared WSL2 '{_wslDistro}' Moby socket active.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OciEngineStatus(Posture, false, DefaultWindowsDockerPipeUri, "kata-wsl2", 0, ex.Message);
        }

        return new OciEngineStatus(
            Posture: Posture,
            Running: false,
            DockerSocketUri: DefaultWindowsDockerPipeUri,
            IsolationRuntime: "kata-wsl2",
            ActiveContainers: 0,
            Details: "0 containers / WSL2 Moby engine idle.");
    }

    public async ValueTask<OciEngineStatus> EnsureStartedAsync(CancellationToken ct = default)
    {
        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        if (current.Running)
        {
            return current;
        }

        try
        {
            // Single-instance guard: flock /run/intochat-dockerd.lock ensures zero duplicate dockerd processes inside WSL2.
            var startCmd = "if ! test -S /var/run/docker.sock; then "
                + "nohup flock -n /run/intochat-dockerd.lock dockerd --host=unix:///var/run/docker.sock >/var/log/intochat-dockerd.log 2>&1 & "
                + "for i in 1 2 3 4 5 6 7 8 9 10; do test -S /var/run/docker.sock && break; sleep 0.2; done; "
                + "fi";
            var start = await _processes.RunAsync(
                "wsl.exe",
                ["-d", _wslDistro, "-u", "root", "--", "sh", "-c", startCmd],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);

            if (start.ExitCode != 0)
            {
                return new OciEngineStatus(Posture, false, DefaultWindowsDockerPipeUri, "kata-wsl2", 0, start.Detail);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OciEngineStatus(Posture, false, DefaultWindowsDockerPipeUri, "kata-wsl2", 0, ex.Message);
        }

        return await ProbeStatusAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask StopIfIdleAsync(CancellationToken ct = default)
    {
        if (_windowsPipeProbe())
        {
            // Never kill an externally managed host Docker pipe; only manage our dedicated WSL2 distro when idle.
            return;
        }

        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        if (!current.Running || current.ActiveContainers > 0)
        {
            return;
        }

        try
        {
            _ = await _processes.RunAsync(
                "wsl.exe",
                ["-d", _wslDistro, "-u", "root", "--", "sh", "-c", "pkill -TERM dockerd || true"],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "WSL2 Moby idle stop skipped for '{Distro}'.", _wslDistro);
        }
    }

    private async ValueTask<int> CountHostDockerContainersAsync(string dockerHostUri, CancellationToken ct)
    {
        try
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["DOCKER_HOST"] = dockerHostUri };
            var res = await _processes.RunAsync("docker", ["ps", "-q"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
            if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.Output))
            {
                return 0;
            }

            return res.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return 0;
        }
    }
}
