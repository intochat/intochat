using System.Globalization;
using System.Text;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Host.OciEngine;

public sealed class MacOsLimaEngineSupervisor : OciCliSupervisorBase
{
    public const string InstanceName = "intochat-engine";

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
        : base(processes)
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _limaHome = !string.IsNullOrWhiteSpace(limaHome)
            ? Path.GetFullPath(limaHome)
            : Path.Combine(string.IsNullOrWhiteSpace(userProfile) ? "/Users/Shared" : userProfile, ".intochat", "lima");
        _supportsNestedVirtualization = supportsNestedVirtualization ?? false;
        _cpus = Math.Clamp(cpus, 2, 32);
        _memoryGiB = Math.Clamp(memoryGiB, 4, 128);
        _diskGiB = Math.Clamp(diskGiB, 20, 1024);
    }

    public override OciEnginePosture Posture => OciEnginePosture.MacOsLimaMobyKata;

    public string IsolationRuntime => _supportsNestedVirtualization ? "kata-vz" : "sysbox-runc";

    public string SocketPath => Path.Combine(_limaHome, InstanceName, "sock", "docker.sock");

    public string DockerSocketUri => $"unix://{SocketPath.Replace('\\', '/')}";

    public static string GenerateLimaYaml(
        string socketHostPath, bool supportsNestedVirtualization, int cpus = 4, int memoryGiB = 8, int diskGiB = 64)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketHostPath);
        var runtime = supportsNestedVirtualization ? "kata-vz" : "sysbox-runc";
        var normalizedSock = socketHostPath.Replace('\\', '/');
        var nestedLine = supportsNestedVirtualization ? "nestedVirtualization: true\n" : string.Empty;
        return $"""
            # Managed by IntoChat OS - Single Shared On-Demand Moby/Kata Engine
            vmType: "vz"
            cpus: {Math.Clamp(cpus, 2, 32)}
            memory: "{Math.Clamp(memoryGiB, 4, 128)}GiB"
            disk: "{Math.Clamp(diskGiB, 20, 1024)}GiB"
            {nestedLine}mounts: []
            containerd:
              system: true
              user: false
            portForwards:
              - guestSocket: "/var/run/docker.sock"
                hostSocket: "{normalizedSock}"
            provision:
              - mode: system
                script: |
                  #!/bin/sh
                  set -eu
                  # Default isolation runtime: {runtime}
                  systemctl enable --now containerd docker || true
            """;
    }

    public override async ValueTask<OciEngineStatus> ProbeStatusAsync(CancellationToken ct = default)
    {
        try
        {
            var listRes = await Processes.RunAsync("limactl", ["list", InstanceName, "--format", "{{.Status}}"], AppContext.BaseDirectory, BuildLimaEnv(), ct).ConfigureAwait(false);
            var running = listRes.ExitCode == 0 && listRes.Output.Trim().Equals("Running", StringComparison.OrdinalIgnoreCase);
            var activeContainers = running ? (await ProbeDockerContainersAsync(DockerSocketUri, ct).ConfigureAwait(false)).Count : 0;
            return new OciEngineStatus(
                Posture,
                running,
                DockerSocketUri,
                IsolationRuntime,
                activeContainers,
                running ? $"limactl {InstanceName} running (mounts: [])" : $"limactl {InstanceName} stopped (0 VMs)");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return StoppedStatus(Posture, DockerSocketUri, IsolationRuntime, ex.Message);
        }
    }

    protected override async ValueTask<OciEngineStatus> StartEngineAsync(CancellationToken ct)
    {
        _ = Directory.CreateDirectory(Path.Combine(_limaHome, InstanceName, "sock"));
        var yamlPath = Path.Combine(_limaHome, $"{InstanceName}.yaml");
        await File.WriteAllTextAsync(yamlPath, GenerateLimaYaml(SocketPath, _supportsNestedVirtualization, _cpus, _memoryGiB, _diskGiB), ct).ConfigureAwait(false);

        var env = BuildLimaEnv();
        var inspect = await Processes.RunAsync("limactl", ["list", InstanceName, "--format", "{{.Name}}"], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        string[] startArgs = inspect.ExitCode == 0 && inspect.Output.Contains(InstanceName, StringComparison.Ordinal)
            ? ["start", InstanceName, "--tty=false"]
            : ["start", "--name", InstanceName, "--tty=false", yamlPath];

        var startRes = await Processes.RunAsync("limactl", startArgs, AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        return startRes.ExitCode != 0
            ? StoppedStatus(Posture, DockerSocketUri, IsolationRuntime, startRes.Detail)
            : await ProbeStatusAsync(ct).ConfigureAwait(false);
    }

    protected override async ValueTask StopIdleEngineAsync(CancellationToken ct)
        => _ = await Processes.RunAsync("limactl", ["stop", InstanceName], AppContext.BaseDirectory, BuildLimaEnv(), ct).ConfigureAwait(false);

    private Dictionary<string, string> BuildLimaEnv() => new(StringComparer.Ordinal) { ["LIMA_HOME"] = _limaHome };
}
