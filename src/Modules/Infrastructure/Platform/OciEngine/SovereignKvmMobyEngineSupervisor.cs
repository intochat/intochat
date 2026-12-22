using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.OciEngine;

public sealed class SovereignKvmMobyEngineSupervisor : OciCliSupervisorBase
{
    public const string DefaultDataRoot = "/var/lib/intochat/engine";
    public const string DefaultDockerSocketPath = "/var/run/docker.sock";
    public const string DefaultDockerSocketUri = "unix:///var/run/docker.sock";

    private readonly string _dataRoot;
    private readonly string _socketPath;
    private readonly Func<bool> _kvmProbe;
    private readonly Func<string, bool> _fileExists;
    private readonly ILogger _logger;

    public SovereignKvmMobyEngineSupervisor(
        IProcessRunner? processes = null,
        string dataRoot = DefaultDataRoot,
        string socketPath = DefaultDockerSocketPath,
        Func<bool>? kvmProbe = null,
        Func<string, bool>? fileExists = null,
        ILogger<SovereignKvmMobyEngineSupervisor>? logger = null)
        : base(processes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _dataRoot = dataRoot.Trim();
        _socketPath = socketPath.Trim();
        _fileExists = fileExists ?? File.Exists;
        _kvmProbe = kvmProbe ?? (() => _fileExists("/dev/kvm"));
        _logger = (ILogger?)logger ?? NullLogger<SovereignKvmMobyEngineSupervisor>.Instance;
    }

    public override OciEnginePosture Posture => OciEnginePosture.SovereignBareMetalKvmMobyKata;

    public string IsolationRuntime => _kvmProbe() ? "io.containerd.kata.v2" : "sysbox-runc";

    public string DockerSocketUri => $"unix://{_socketPath}";

    public IReadOnlyList<string> BuildDockerdArguments() =>
    [
        $"--data-root={_dataRoot}",
        $"--host={DockerSocketUri}",
        "--containerd=/run/containerd/containerd.sock",
        "--add-runtime=kata=/usr/bin/containerd-shim-kata-v2",
        "--live-restore",
        "--iptables=false",
        "--ip6tables=false",
    ];

    public override async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        if (!_fileExists(_socketPath))
        {
            return StoppedStatus(Posture, DockerSocketUri, IsolationRuntime, $"Moby idle on {_dataRoot} (0 containers).");
        }

        var (reachable, count) = await ProbeDockerContainersAsync(DockerSocketUri, ct).ConfigureAwait(false);
        return reachable
            ? new OciEngineStatus(Posture, true, DockerSocketUri, IsolationRuntime, count, $"Bare-Metal Moby active on {_dataRoot} ({IsolationRuntime}).")
            : StoppedStatus(Posture, DockerSocketUri, IsolationRuntime, "Docker socket unreachable.");
    }

    protected override async ValueTask<OciEngineStatus> StartEngineAsync(CancellationToken ct)
    {
        try
        {
            _ = System.IO.Directory.CreateDirectory(_dataRoot);
            var containerdRoot = Path.Combine(_dataRoot, "containerd");
            _ = System.IO.Directory.CreateDirectory(containerdRoot);
            if (!File.Exists("/run/containerd/containerd.sock"))
            {
                _ = Processes.Detach("containerd", ["--root", containerdRoot, "--state", "/run/containerd", "--address", "/run/containerd/containerd.sock"], AppContext.BaseDirectory);
            }

            _ = Processes.Detach("dockerd", [.. BuildDockerdArguments()], AppContext.BaseDirectory);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StoppedStatus(Posture, DockerSocketUri, IsolationRuntime, ex.Message);
        }

        return await ProbeStatusAsync(ct).ConfigureAwait(false);
    }

    protected override ValueTask StopIdleEngineAsync(CancellationToken ct)
    {
        _logger.LogDebug("Sovereign KVM Moby idle check: 0 active containers on '{DataRoot}' (PID 1 direct supervision, no systemd).", _dataRoot);
        return ValueTask.CompletedTask;
    }
}
