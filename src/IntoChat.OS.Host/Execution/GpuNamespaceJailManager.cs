using IntoChat.OS.Capabilities.Storage.Confinement;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Host.Execution;

public sealed record GpuJailTopology(
    string NamespaceName = "intochat-gpu-ns",
    string HostVethName = "veth-gpu0",
    string JailVethName = "veth-gpu1",
    string HostVethIpCidr = "10.254.0.1/30",
    string JailVethIpCidr = "10.254.0.2/30",
    string JailHostIp = "10.254.0.2",
    int OllamaPort = 11435,
    int NvidiaPairPort = 11434,
    string VerifiedModelsReadOnlyPath = "/var/lib/intochat/models");

public sealed record GpuJailProcessSpec(
    string WorkerName,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> EnvironmentVariables,
    long MaxMemoryBytes = 32L * 1024 * 1024 * 1024,
    int MaxProcesses = 64);

public sealed class GpuNamespaceJailManager
{
    public static readonly string[] AllowedGpuDeviceNodes =
    [
        "/dev/nvidia0",
        "/dev/nvidia1",
        "/dev/nvidiactl",
        "/dev/nvidia-uvm",
        "/dev/nvidia-uvm-tools",
        "/dev/nvidia-modeset",
        "/dev/dri/renderD128",
        "/dev/dri/renderD129",
        "/dev/kfd",
        "/dev/accel/accel0",
    ];

    private readonly IConfinedProcessRunner _runner;
    private readonly Action<IReadOnlyList<(string Binary, string[] Args)>>? _provisioningHook;
    private int _provisioned;

    public GpuNamespaceJailManager(
        IConfinedProcessRunner runner,
        Action<IReadOnlyList<(string Binary, string[] Args)>>? provisioningHook = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _provisioningHook = provisioningHook;
    }

    public bool IsProvisioned => Volatile.Read(ref _provisioned) != 0;

    public static IReadOnlyList<(string Binary, string[] Args)> BuildProvisioningPlan(GpuJailTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentException.ThrowIfNullOrWhiteSpace(topology.NamespaceName);

        return
        [
            ("ip", ["netns", "add", topology.NamespaceName]),
            ("ip", ["link", "add", topology.HostVethName, "type", "veth", "peer", "name", topology.JailVethName]),
            ("ip", ["link", "set", topology.JailVethName, "netns", topology.NamespaceName]),
            ("ip", ["addr", "add", topology.HostVethIpCidr, "dev", topology.HostVethName]),
            ("ip", ["link", "set", topology.HostVethName, "up"]),
            ("ip", ["-n", topology.NamespaceName, "link", "set", "lo", "up"]),
            ("ip", ["-n", topology.NamespaceName, "addr", "add", topology.JailVethIpCidr, "dev", topology.JailVethName]),
            ("ip", ["-n", topology.NamespaceName, "link", "set", topology.JailVethName, "up"]),
            ("nft", ["add", "table", "inet", "intochat_gpu_jail"]),
            ("nft", ["add", "chain", "inet", "intochat_gpu_jail", "forward", "{ type filter hook forward priority 0 ; policy accept ; }"]),
            ("nft", ["add", "rule", "inet", "intochat_gpu_jail", "forward", "iifname", topology.HostVethName, "oifname", "!= \"wg-personal0\"", "drop"]),
        ];
    }

    public Task EnsureNamespaceProvisionedAsync(GpuJailTopology topology, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ct.ThrowIfCancellationRequested();

        var normalizedModels = PathConfinement.Normalize(topology.VerifiedModelsReadOnlyPath);
        if (System.IO.Directory.Exists(normalizedModels))
        {
            PathConfinement.RequireNoLinks(normalizedModels);
        }

        var plan = BuildProvisioningPlan(topology);
        _provisioningHook?.Invoke(plan);
        Interlocked.Exchange(ref _provisioned, 1);
        return Task.CompletedTask;
    }

    public ConfinementSpec BuildConfinementSpec(GpuJailTopology topology, GpuJailProcessSpec spec)
    {
        ArgumentNullException.ThrowIfNull(topology);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.WorkerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.ExecutablePath);

        var normalizedModels = ValidateModelsPath(topology.VerifiedModelsReadOnlyPath);
        var sanitizedEnv = SanitizeEnvironment(spec.EnvironmentVariables);
        var readOnlyMounts = CollectReadOnlyMounts(normalizedModels);
        var (executable, args) = ResolveNamespaceEntryCommand(topology, spec);

        return new ConfinementSpec(
            SandboxId: $"gpu-jail-{spec.WorkerName}",
            ExecutablePath: executable,
            Arguments: args,
            WorkingDirectory: spec.WorkingDirectory,
            ReadOnlyPaths: readOnlyMounts,
            ReadWritePaths: [],
            CleanEnvironment: sanitizedEnv,
            Network: OperatingSystem.IsWindows() ? NetworkPolicy.LoopbackOnly : NetworkPolicy.None,
            MaxMemoryBytes: spec.MaxMemoryBytes,
            MaxProcesses: spec.MaxProcesses,
            PreferAppContainer: false);
    }

    public ConfinedProcessSession SpawnInGpuJail(GpuJailTopology topology, GpuJailProcessSpec spec)
        => _runner.StartSession(BuildConfinementSpec(topology, spec));

    private static string ValidateModelsPath(string verifiedModelsReadOnlyPath)
    {
        var normalizedModels = PathConfinement.Normalize(verifiedModelsReadOnlyPath);
        if (System.IO.Directory.Exists(normalizedModels))
        {
            _ = PathConfinement.Resolve([normalizedModels], normalizedModels);
            PathConfinement.RequireNoLinks(normalizedModels);
        }

        return normalizedModels;
    }

    private static Dictionary<string, string> SanitizeEnvironment(IReadOnlyDictionary<string, string> source)
    {
        var sanitizedEnv = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, val) in source)
        {
            if (!ChildEnvironmentPolicy.IsBlockedSecretVariableName(key))
            {
                sanitizedEnv[key] = val;
            }
        }

        sanitizedEnv["INTOCHAT_SECCOMP_PROFILE"] = "gpu-jail";
        return sanitizedEnv;
    }

    private static List<string> CollectReadOnlyMounts(string normalizedModels)
    {
        var readOnlyMounts = new List<string> { normalizedModels };
        foreach (var devNode in AllowedGpuDeviceNodes)
        {
            if (File.Exists(devNode))
            {
                readOnlyMounts.Add(devNode);
            }
        }

        return readOnlyMounts;
    }

    private static (string Executable, List<string> Args) ResolveNamespaceEntryCommand(
        GpuJailTopology topology,
        GpuJailProcessSpec spec)
    {
        var executable = spec.ExecutablePath;
        var args = spec.Arguments.ToList();
        if (OperatingSystem.IsLinux() && File.Exists($"/var/run/netns/{topology.NamespaceName}"))
        {
            args.InsertRange(0, ["netns", "exec", topology.NamespaceName, executable]);
            executable = "/usr/sbin/ip";
        }

        return (executable, args);
    }
}
