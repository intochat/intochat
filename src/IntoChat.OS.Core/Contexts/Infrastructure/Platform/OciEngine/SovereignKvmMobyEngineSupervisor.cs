using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.OciEngine;

/// <summary>
/// Supervises the single Bare-Metal Sovereign OS (<c>linux-6.12-sovereign</c>) Moby <c>dockerd</c> +
/// <c>containerd</c> + <c>kata-rs</c> (<c>/dev/kvm</c>) engine rooted on encrypted <c>PART4</c>
/// (<c>/var/lib/intochat/engine</c>). Starts strictly on-demand when an OCI compartment or CI pod is requested.
/// </summary>
public sealed class SovereignKvmMobyEngineSupervisor : IOciEngineSupervisor
{
    public const string DefaultDataRoot = "/var/lib/intochat/engine";
    public const string DefaultDockerSocketPath = "/var/run/docker.sock";
    public const string DefaultDockerSocketUri = "unix:///var/run/docker.sock";

    private readonly IProcessRunner _processes;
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
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        _processes = processes ?? new SystemProcessRunner();
        _dataRoot = dataRoot.Trim();
        _socketPath = socketPath.Trim();
        _fileExists = fileExists ?? File.Exists;
        _kvmProbe = kvmProbe ?? (() => _fileExists("/dev/kvm"));
        _logger = (ILogger?)logger ?? NullLogger<SovereignKvmMobyEngineSupervisor>.Instance;
    }

    public OciEnginePosture Posture => OciEnginePosture.SovereignBareMetalKvmMobyKata;

    public string IsolationRuntime => _kvmProbe() ? "io.containerd.kata.v2" : "sysbox-runc";

    public string DockerSocketUri => $"unix://{_socketPath}";

    public IReadOnlyList<string> BuildDockerdArguments() =>
    [
        $"--data-root={_dataRoot}",
        $"--host={DockerSocketUri}",
        "--containerd=/run/containerd/containerd.sock",
        $"--add-runtime=kata={ResolveKataShimPath()}",
        "--live-restore",
        "--iptables=false",
        "--ip6tables=false",
    ];

    public async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        if (!_fileExists(_socketPath))
        {
            return new OciEngineStatus(
                Posture: Posture,
                Running: false,
                DockerSocketUri: DockerSocketUri,
                IsolationRuntime: IsolationRuntime,
                ActiveContainers: 0,
                Details: $"Moby idle on {_dataRoot} (0 containers).");
        }

        try
        {
            var env = new Dictionary<string, string>(StringComparer.Ordinal) { ["DOCKER_HOST"] = DockerSocketUri };
            var ps = await _processes.RunAsync("docker", ["ps", "-q"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
            if (ps.ExitCode == 0)
            {
                var count = string.IsNullOrWhiteSpace(ps.Output)
                    ? 0
                    : ps.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
                return new OciEngineStatus(
                    Posture: Posture,
                    Running: true,
                    DockerSocketUri: DockerSocketUri,
                    IsolationRuntime: IsolationRuntime,
                    ActiveContainers: count,
                    Details: $"Bare-Metal Moby active on {_dataRoot} ({IsolationRuntime}).");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OciEngineStatus(Posture, false, DockerSocketUri, IsolationRuntime, 0, ex.Message);
        }

        return new OciEngineStatus(Posture, false, DockerSocketUri, IsolationRuntime, 0, "Docker socket unreachable.");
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
            Directory.CreateDirectory(_dataRoot);
            var systemctl = await _processes.RunAsync(
                "systemctl",
                ["start", "intochat-engine.service"],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);

            if (systemctl.ExitCode != 0)
            {
                _ = _processes.Detach("dockerd", [.. BuildDockerdArguments()], AppContext.BaseDirectory);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OciEngineStatus(Posture, false, DockerSocketUri, IsolationRuntime, 0, ex.Message);
        }

        return await ProbeStatusAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask StopIfIdleAsync(CancellationToken ct = default)
    {
        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        if (!current.Running || current.ActiveContainers > 0)
        {
            return;
        }

        try
        {
            _ = await _processes.RunAsync(
                "systemctl",
                ["stop", "intochat-engine.service"],
                AppContext.BaseDirectory,
                environment: null,
                ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Sovereign KVM Moby idle stop skipped on '{DataRoot}'.", _dataRoot);
        }
    }

    private static string ResolveKataShimPath()
        => "/usr/bin/containerd-shim-kata-v2";
}
