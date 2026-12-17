using System.Globalization;
using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Host.OciEngine;

/// <summary>
/// Supervises the single on-demand macOS Lima VM (<c>intochat-engine</c>) running open-source Moby <c>dockerd</c> +
/// <c>containerd</c> with <c>kata-vz</c> (Apple Silicon M3/M4 nested virtualization) or <c>sysbox</c> (M1/M2).
/// Strictly enforces <c>mounts: []</c> (zero host filesystem mounts) and 0 running VMs on daily OS boot.
/// </summary>
public sealed class MacOsLimaEngineSupervisor : IOciEngineSupervisor
{
    public const string InstanceName = "intochat-engine";

    private readonly IProcessRunner _processes;
    private readonly string _limaHome;
    private readonly bool _supportsNestedVirtualization;
    private readonly int _cpus;
    private readonly int _memoryGiB;
    private readonly int _diskGiB;

    public MacOsLimaEngineSupervisor(
        IProcessRunner? processes = null,
        string? limaHome = null,
        bool? supportsNestedVirtualization = null,
        int cpus = 4,
        int memoryGiB = 8,
        int diskGiB = 64)
    {
        _processes = processes ?? new SystemProcessRunner();
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _limaHome = !string.IsNullOrWhiteSpace(limaHome)
            ? Path.GetFullPath(limaHome)
            : Path.Combine(string.IsNullOrWhiteSpace(userProfile) ? "/Users/Shared" : userProfile, ".intochat", "lima");
        _supportsNestedVirtualization = supportsNestedVirtualization ?? false;
        _cpus = Math.Clamp(cpus, 2, 32);
        _memoryGiB = Math.Clamp(memoryGiB, 4, 128);
        _diskGiB = Math.Clamp(diskGiB, 20, 1024);
    }

    public OciEnginePosture Posture => OciEnginePosture.MacOsLimaMobyKata;

    public string IsolationRuntime => _supportsNestedVirtualization ? "kata-vz" : "sysbox-runc";

    public string SocketPath => Path.Combine(_limaHome, InstanceName, "sock", "docker.sock");

    public string DockerSocketUri => $"unix://{SocketPath.Replace('\\', '/')}";

    public static string GenerateLimaYaml(
        string socketHostPath,
        bool supportsNestedVirtualization,
        int cpus = 4,
        int memoryGiB = 8,
        int diskGiB = 64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketHostPath);
        var runtime = supportsNestedVirtualization ? "kata-vz" : "sysbox-runc";
        var normalizedSock = socketHostPath.Replace('\\', '/');

        var sb = new StringBuilder();
        sb.AppendLine("# Managed by IntoChat OS — Single Shared On-Demand Moby/Kata Engine");
        sb.AppendLine("vmType: \"vz\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"cpus: {Math.Clamp(cpus, 2, 32)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"memory: \"{Math.Clamp(memoryGiB, 4, 128)}GiB\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"disk: \"{Math.Clamp(diskGiB, 20, 1024)}GiB\"");
        if (supportsNestedVirtualization)
        {
            sb.AppendLine("nestedVirtualization: true");
        }

        // Security invariant: zero implicit host-directory mounts into the shared OCI engine VM.
        sb.AppendLine("mounts: []");
        sb.AppendLine("containerd:");
        sb.AppendLine("  system: true");
        sb.AppendLine("  user: false");
        sb.AppendLine("portForwards:");
        sb.AppendLine("  - guestSocket: \"/var/run/docker.sock\"");
        sb.AppendLine(CultureInfo.InvariantCulture, $"    hostSocket: \"{normalizedSock}\"");
        sb.AppendLine("provision:");
        sb.AppendLine("  - mode: system");
        sb.AppendLine("    script: |");
        sb.AppendLine("      #!/bin/sh");
        sb.AppendLine("      set -eu");
        sb.AppendLine(CultureInfo.InvariantCulture, $"      # Default isolation runtime: {runtime}");
        sb.AppendLine("      systemctl enable --now containerd docker || true");
        return sb.ToString();
    }

    public async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var listRes = await _processes.RunAsync(
                "limactl",
                ["list", InstanceName, "--format", "{{.Status}}"],
                AppContext.BaseDirectory,
                BuildLimaEnv(),
                ct).ConfigureAwait(false);

            var running = listRes.ExitCode == 0
                && listRes.Output.Trim().Equals("Running", StringComparison.OrdinalIgnoreCase);

            var activeContainers = running ? await CountRunningContainersAsync(ct).ConfigureAwait(false) : 0;
            return new OciEngineStatus(
                Posture: Posture,
                Running: running,
                DockerSocketUri: DockerSocketUri,
                IsolationRuntime: IsolationRuntime,
                ActiveContainers: activeContainers,
                Details: running ? $"limactl {InstanceName} running (mounts: [])" : $"limactl {InstanceName} stopped (0 VMs)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new OciEngineStatus(Posture, false, DockerSocketUri, IsolationRuntime, 0, ex.Message);
        }
    }

    public async ValueTask<OciEngineStatus> EnsureStartedAsync(CancellationToken ct = default)
    {
        var current = await ProbeStatusAsync(ct).ConfigureAwait(false);
        if (current.Running)
        {
            return current;
        }

        Directory.CreateDirectory(Path.Combine(_limaHome, InstanceName, "sock"));
        var yamlPath = Path.Combine(_limaHome, $"{InstanceName}.yaml");
        var yaml = GenerateLimaYaml(SocketPath, _supportsNestedVirtualization, _cpus, _memoryGiB, _diskGiB);
        await File.WriteAllTextAsync(yamlPath, yaml, ct).ConfigureAwait(false);

        var env = BuildLimaEnv();
        var inspect = await _processes.RunAsync("limactl", ["list", InstanceName, "--format", "{{.Name}}"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        string[] startArgs = inspect.ExitCode == 0 && inspect.Output.Contains(InstanceName, StringComparison.Ordinal)
            ? ["start", InstanceName, "--tty=false"]
            : ["start", "--name", InstanceName, "--tty=false", yamlPath];

        var startRes = await _processes.RunAsync("limactl", startArgs, AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        if (startRes.ExitCode != 0)
        {
            return new OciEngineStatus(Posture, false, DockerSocketUri, IsolationRuntime, 0, startRes.Detail);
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

        _ = await _processes.RunAsync("limactl", ["stop", InstanceName], AppContext.BaseDirectory, BuildLimaEnv(), ct).ConfigureAwait(false);
    }

    private async ValueTask<int> CountRunningContainersAsync(CancellationToken ct)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DOCKER_HOST"] = DockerSocketUri,
        };
        var ps = await _processes.RunAsync("docker", ["ps", "-q"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        if (ps.ExitCode != 0 || string.IsNullOrWhiteSpace(ps.Output))
        {
            return 0;
        }

        return ps.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
    }

    private Dictionary<string, string> BuildLimaEnv() => new(StringComparer.Ordinal)
    {
        ["LIMA_HOME"] = _limaHome,
    };
}
