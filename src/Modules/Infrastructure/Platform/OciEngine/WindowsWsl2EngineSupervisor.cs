using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.OciEngine;

public sealed class WindowsWsl2EngineSupervisor : OciCliSupervisorBase
{
    public const string DefaultWindowsDockerPipeUri = "npipe:////./pipe/docker_engine";
    public const string DefaultWslDistro = "intochat-engine";
    public const string WslDockerSocketPath = "/var/run/docker.sock";

    private readonly string _wslDistro;
    private readonly Func<bool> _windowsPipeProbe;
    private readonly ILogger _logger;

    public WindowsWsl2EngineSupervisor(
        IProcessRunner? processes = null,
        string wslDistro = DefaultWslDistro,
        Func<bool>? windowsPipeProbe = null,
        ILogger<WindowsWsl2EngineSupervisor>? logger = null)
        : base(processes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(wslDistro);
        _wslDistro = wslDistro.Trim();
        _windowsPipeProbe = windowsPipeProbe ?? (static () => OperatingSystem.IsWindows() && File.Exists(@"\\.\pipe\docker_engine"));
        _logger = (ILogger?)logger ?? NullLogger<WindowsWsl2EngineSupervisor>.Instance;
    }

    public override OciEnginePosture Posture => OciEnginePosture.WindowsWsl2MobyKata;

    public override async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        if (_windowsPipeProbe())
        {
            var (_, count) = await ProbeDockerContainersAsync(DefaultWindowsDockerPipeUri, ct).ConfigureAwait(false);
            return new OciEngineStatus(Posture, true, DefaultWindowsDockerPipeUri, "wsl2-moby", count, "Shared Windows docker_engine named pipe active.");
        }

        return await ProbeWslSocketAsync(ct).ConfigureAwait(false);
    }

    protected override bool CanStopWhenIdle() => !_windowsPipeProbe();

    protected override async ValueTask<OciEngineStatus> StartEngineAsync(CancellationToken ct)
    {
        try
        {
            const string startCmd = "if ! test -S /var/run/docker.sock; then nohup flock -n /run/intochat-dockerd.lock dockerd --host=unix:///var/run/docker.sock >/var/log/intochat-dockerd.log 2>&1 & for i in 1 2 3 4 5 6 7 8 9 10; do test -S /var/run/docker.sock && break; sleep 0.2; done; fi";
            var start = await Processes.RunAsync("wsl.exe", ["-d", _wslDistro, "-u", "root", "--", "sh", "-c", startCmd], AppContext.BaseDirectory, null, ct).ConfigureAwait(false);
            return start.ExitCode != 0
                ? StoppedStatus(Posture, DefaultWindowsDockerPipeUri, "kata-wsl2", start.Detail)
                : await ProbeStatusAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StoppedStatus(Posture, DefaultWindowsDockerPipeUri, "kata-wsl2", ex.Message);
        }
    }

    protected override async ValueTask StopIdleEngineAsync(CancellationToken ct)
    {
        try
        {
            _ = await Processes.RunAsync("wsl.exe", ["-d", _wslDistro, "-u", "root", "--", "sh", "-c", "pkill -TERM dockerd || true"], AppContext.BaseDirectory, null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "WSL2 Moby idle stop skipped for '{Distro}'.", _wslDistro);
        }
    }

    private async ValueTask<OciEngineStatus> ProbeWslSocketAsync(CancellationToken ct)
    {
        try
        {
            var probe = await Processes.RunAsync("wsl.exe", ["-d", _wslDistro, "--", "sh", "-c", "test -S /var/run/docker.sock && docker ps -q | wc -l"], AppContext.BaseDirectory, null, ct).ConfigureAwait(false);
            if (probe.ExitCode == 0)
            {
                _ = int.TryParse(probe.Output.Trim(), out var count);
                return new OciEngineStatus(Posture, true, $"wsl://{_wslDistro}{WslDockerSocketPath}", "kata-wsl2", Math.Max(0, count), $"Shared WSL2 '{_wslDistro}' Moby socket active.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StoppedStatus(Posture, DefaultWindowsDockerPipeUri, "kata-wsl2", ex.Message);
        }

        return StoppedStatus(Posture, DefaultWindowsDockerPipeUri, "kata-wsl2", "0 containers / WSL2 Moby engine idle.");
    }
}
