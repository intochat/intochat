using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.OciEngine;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Strategies;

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

        return OperatingSystem.IsWindows()
            ? new WindowsWsl2EngineSupervisor(processRunner)
            : new SovereignKvmMobyEngineSupervisor(processRunner);
    }

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(_supervisor);
        services.TryAddSingleton<IIsolationStrategy>(this);
    }

    public bool SupportsTier(WorkloadIsolationTier tier) => tier is WorkloadIsolationTier.CoreNative
        or WorkloadIsolationTier.MicroSandbox
        or WorkloadIsolationTier.OciContainer;

    public static IReadOnlyList<string> BuildSharedMobyRunArguments(
        string imageOrRootfs, IReadOnlyList<string> commandArgs, string? isolationRuntime = null, string? workspaceMountPath = null, bool allowNetwork = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageOrRootfs);
        ArgumentNullException.ThrowIfNull(commandArgs);
        var args = new List<string> { "run", "--rm", "--security-opt=no-new-privileges", "--cap-drop=ALL" };
        if (!string.IsNullOrWhiteSpace(isolationRuntime) && !string.Equals(isolationRuntime, "wsl2-moby", StringComparison.OrdinalIgnoreCase))
        {
            args.Add($"--runtime={isolationRuntime.Trim()}");
        }
        if (!allowNetwork) { args.Add("--network=none"); }
        if (!string.IsNullOrWhiteSpace(workspaceMountPath))
        {
            args.AddRange(["-v", $"{Path.GetFullPath(workspaceMountPath)}:/workspace", "-w", "/workspace"]);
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
            return await RunContainerAsync(executableOrImage, arguments, environment, ct).ConfigureAwait(false);
        }

        var confined = await _microRunner.RunAsync(CreateMicroSpec(executableOrImage, arguments, environment), ct).ConfigureAwait(false);
        return confined.ExitCode;
    }

    private async ValueTask<int> RunContainerAsync(
        string imageOrRootfs,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment,
        CancellationToken ct)
    {
        var status = await _supervisor.EnsureStartedAsync(ct).ConfigureAwait(false);
        if (!status.Running)
        {
            throw new InvalidOperationException($"Shared Moby/Kata OCI engine ({status.Posture}) could not be started: {status.Details ?? "daemon unreachable"}");
        }

        var env = environment is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(environment, StringComparer.Ordinal);
        if (!status.DockerSocketUri.StartsWith("wsl://", StringComparison.OrdinalIgnoreCase))
        {
            env["DOCKER_HOST"] = status.DockerSocketUri;
        }

        var ociArgs = BuildSharedMobyRunArguments(imageOrRootfs, arguments, status.IsolationRuntime);
        var res = await _processes.RunAsync("docker", [.. ociArgs], AppContext.BaseDirectory, env, ct).ConfigureAwait(false);
        return res.ExitCode;
    }

    internal static ConfinementSpec CreateMicroSpec(
        string executable,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment)
        => new(
            SandboxId: "micro-" + Guid.NewGuid().ToString("N")[..8],
            ExecutablePath: executable,
            Arguments: arguments,
            WorkingDirectory: AppContext.BaseDirectory,
            ReadOnlyPaths: [AppContext.BaseDirectory],
            ReadWritePaths: [],
            CleanEnvironment: environment ?? new Dictionary<string, string>(StringComparer.Ordinal));
}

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
            return remoteExecutor is null
                ? throw new InvalidOperationException("No paired Main OS / Mesh compute node is reachable to offload Tier-3 OCI container execution.")
                : await remoteExecutor(executableOrImage, arguments, environment, ct).ConfigureAwait(false);
        }

        var confined = await _localMicroRunner.RunAsync(SharedMobyOciIsolationStrategy.CreateMicroSpec(executableOrImage, arguments, environment), ct).ConfigureAwait(false);
        return confined.ExitCode;
    }
}
