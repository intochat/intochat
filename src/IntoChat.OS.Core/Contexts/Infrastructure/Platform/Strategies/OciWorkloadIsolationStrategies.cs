using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.OciEngine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Strategies;

/// <summary>
/// Tier-3 Shared On-Demand Moby/Kata OCI Container Isolation Strategy.
/// Delegates engine startup to <see cref="IOciEngineSupervisor"/> so <c>agent-devcontainers-orchestrator</c>,
/// <c>self-hosted-ci-runners</c>, and <c>Sculta</c> share strictly ONE Moby <c>dockerd</c> + <c>containerd</c>
/// (<c>kata</c>/<c>sysbox</c>) socket while keeping normal daily OS boot at 0 containers and 0 VMs.
/// </summary>
public sealed class SharedMobyOciIsolationStrategy(
    IOciEngineSupervisor? engineSupervisor = null,
    IProcessRunner? processRunner = null,
    ILoggerFactory? loggerFactory = null) : IIsolationStrategy
{
    private readonly IOciEngineSupervisor _supervisor = engineSupervisor ?? CreatePlatformSupervisor(processRunner);
    private readonly IProcessRunner _processes = processRunner ?? new SystemProcessRunner();
    private readonly IConfinedProcessRunner _microRunner = ConfinedProcessRunners.ForCurrentPlatform(loggerFactory);

    public string Name => "SharedMobyOci";

    public IOciEngineSupervisor EngineSupervisor => _supervisor;

    public bool SupportsLocalOciContainers => true;

    public bool OffloadsOciToMesh => false;

    public static IOciEngineSupervisor CreatePlatformSupervisor(IProcessRunner? processRunner = null)
    {
        if (OperatingSystem.IsMacOS())
        {
            return new MacOsLimaEngineSupervisor(processRunner);
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsWsl2EngineSupervisor(processRunner);
        }

        return new SovereignKvmMobyEngineSupervisor(processRunner);
    }

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(_supervisor);
        services.TryAddSingleton<IIsolationStrategy>(this);
    }

    public bool SupportsTier(WorkloadIsolationTier tier) => tier switch
    {
        WorkloadIsolationTier.CoreNative => true,
        WorkloadIsolationTier.MicroSandbox => true,
        WorkloadIsolationTier.OciContainer => true,
        _ => false,
    };

    public static IReadOnlyList<string> BuildSharedMobyRunArguments(
        string imageOrRootfs,
        IReadOnlyList<string> commandArgs,
        string? isolationRuntime = null,
        string? workspaceMountPath = null,
        bool allowNetwork = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageOrRootfs);
        ArgumentNullException.ThrowIfNull(commandArgs);

        var args = new List<string>
        {
            "run",
            "--rm",
            "--security-opt=no-new-privileges",
            "--cap-drop=ALL",
        };

        if (!string.IsNullOrWhiteSpace(isolationRuntime)
            && !string.Equals(isolationRuntime, "wsl2-moby", StringComparison.OrdinalIgnoreCase))
        {
            args.Add($"--runtime={isolationRuntime.Trim()}");
        }

        if (!allowNetwork)
        {
            args.Add("--network=none");
        }

        if (!string.IsNullOrWhiteSpace(workspaceMountPath))
        {
            args.Add("-v");
            args.Add($"{Path.GetFullPath(workspaceMountPath)}:/workspace");
            args.Add("-w");
            args.Add("/workspace");
        }

        args.Add(imageOrRootfs);
        args.AddRange(commandArgs);
        return args;
    }

    public async ValueTask<int> RunIsolatedAsync(
        WorkloadIsolationTier tier,
        string executableOrImage,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableOrImage);
        ArgumentNullException.ThrowIfNull(arguments);

        if (tier == WorkloadIsolationTier.OciContainer)
        {
            var status = await _supervisor.EnsureStartedAsync(ct).ConfigureAwait(false);
            if (!status.Running)
            {
                throw new InvalidOperationException(
                    $"Shared Moby/Kata OCI engine ({status.Posture}) could not be started: {status.Details ?? "daemon unreachable"}");
            }

            var ociArgs = BuildSharedMobyRunArguments(executableOrImage, arguments, status.IsolationRuntime);
            var env = new Dictionary<string, string>(StringComparer.Ordinal);
            if (environment is not null)
            {
                foreach (var (k, v) in environment)
                {
                    env[k] = v;
                }
            }

            if (!status.DockerSocketUri.StartsWith("wsl://", StringComparison.OrdinalIgnoreCase))
            {
                env["DOCKER_HOST"] = status.DockerSocketUri;
            }

            var res = await _processes.RunAsync("docker", [.. ociArgs], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
            return res.ExitCode;
        }

        var confined = await _microRunner.RunAsync(new ConfinementSpec(
            SandboxId: "micro-" + Guid.NewGuid().ToString("N")[..8],
            ExecutablePath: executableOrImage,
            Arguments: arguments,
            WorkingDirectory: AppContext.BaseDirectory,
            ReadOnlyPaths: [AppContext.BaseDirectory],
            ReadWritePaths: [],
            CleanEnvironment: environment ?? new Dictionary<string, string>(StringComparer.Ordinal)), ct).ConfigureAwait(false);
        return confined.ExitCode;
    }
}

/// <summary>
/// Tier-3 Remote Mesh OCI Offload Strategy for Portable USB (<c>F:\</c>) and IntoChat Phone nodes:
/// keeps the local host zero-Docker while transparently delegating heavy OCI container builds/sandboxes
/// over <c>wg-mesh0</c> (<c>:7443</c> mTLS) to the owner's Main OS PC or self-hosted server.
/// </summary>
public sealed class RemoteMeshOciIsolationStrategy(
    Func<string, IReadOnlyList<string>, IReadOnlyDictionary<string, string>?, CancellationToken, ValueTask<int>>? remoteExecutor = null,
    ILoggerFactory? loggerFactory = null) : IIsolationStrategy
{
    private readonly IConfinedProcessRunner _localMicroRunner = ConfinedProcessRunners.ForCurrentPlatform(loggerFactory);

    public string Name => "RemoteMeshOci";

    public bool SupportsLocalOciContainers => false;

    public bool OffloadsOciToMesh => true;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IIsolationStrategy>(this);
    }

    public bool SupportsTier(WorkloadIsolationTier tier) => tier switch
    {
        WorkloadIsolationTier.CoreNative => true,
        WorkloadIsolationTier.MicroSandbox => true,
        WorkloadIsolationTier.OciContainer => remoteExecutor is not null,
        _ => false,
    };

    public async ValueTask<int> RunIsolatedAsync(
        WorkloadIsolationTier tier,
        string executableOrImage,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableOrImage);
        ArgumentNullException.ThrowIfNull(arguments);

        if (tier == WorkloadIsolationTier.OciContainer)
        {
            if (remoteExecutor is null)
            {
                throw new InvalidOperationException("No paired Main OS / Mesh compute node is reachable to offload Tier-3 OCI container execution.");
            }

            return await remoteExecutor(executableOrImage, arguments, environment, ct).ConfigureAwait(false);
        }

        var confined = await _localMicroRunner.RunAsync(new ConfinementSpec(
            SandboxId: "micro-" + Guid.NewGuid().ToString("N")[..8],
            ExecutablePath: executableOrImage,
            Arguments: arguments,
            WorkingDirectory: AppContext.BaseDirectory,
            ReadOnlyPaths: [AppContext.BaseDirectory],
            ReadWritePaths: [],
            CleanEnvironment: environment ?? new Dictionary<string, string>(StringComparer.Ordinal)), ct).ConfigureAwait(false);
        return confined.ExitCode;
    }
}
