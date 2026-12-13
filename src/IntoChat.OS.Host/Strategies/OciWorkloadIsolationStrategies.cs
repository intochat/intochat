using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Strategies;

/// <summary>
/// Tier-3 Rootless OCI Container Isolation Strategy (<c>podman</c> / <c>crun</c> user-namespace confinement)
/// exposing a Docker-compatible CLI/socket surface on Installed Main OS without any root daemon (`dockerd`).
/// </summary>
public sealed class RootlessOciIsolationStrategy(ILoggerFactory? loggerFactory = null) : IIsolationStrategy
{
    private readonly IConfinedProcessRunner _microRunner = ConfinedProcessRunners.ForCurrentPlatform(loggerFactory);

    public string Name => "RootlessOci";

    public bool SupportsLocalOciContainers => DetectLocalRootlessRuntime() is not null;

    public bool OffloadsOciToMesh => false;

    public void Register(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IIsolationStrategy>(this);
    }

    public bool SupportsTier(WorkloadIsolationTier tier) => tier switch
    {
        WorkloadIsolationTier.CoreNative => true,
        WorkloadIsolationTier.MicroSandbox => true,
        WorkloadIsolationTier.OciContainer => DetectLocalRootlessRuntime() is not null,
        _ => false,
    };

    public static string? DetectLocalRootlessRuntime()
    {
        var xdgRuntime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        if (!string.IsNullOrWhiteSpace(xdgRuntime) && File.Exists(Path.Combine(xdgRuntime, "podman", "podman.sock")))
        {
            return "podman";
        }

        foreach (var candidate in (string[])["podman", "crun", "docker"])
        {
            if (IsExecutableOnPath(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public static IReadOnlyList<string> BuildRootlessOciRunArguments(
        string imageOrRootfs,
        IReadOnlyList<string> commandArgs,
        string? workspaceMountPath = null,
        bool allowNetwork = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageOrRootfs);
        ArgumentNullException.ThrowIfNull(commandArgs);

        var args = new List<string>
        {
            "run",
            "--rm",
            "--userns=keep-id",
            "--security-opt=no-new-privileges",
            "--cap-drop=ALL",
        };

        if (!allowNetwork)
        {
            args.Add("--network=none");
        }

        if (!string.IsNullOrWhiteSpace(workspaceMountPath))
        {
            args.Add("-v");
            args.Add($"{Path.GetFullPath(workspaceMountPath)}:/workspace:Z");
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
            var runtime = DetectLocalRootlessRuntime()
                ?? throw new InvalidOperationException("No rootless OCI runtime (podman/crun) is available on this host.");
            var ociArgs = BuildRootlessOciRunArguments(executableOrImage, arguments);
            var res = await HostProcess.RunAsync(new HostProcessRequest(runtime, ociArgs)
            {
                Environment = environment,
                KillWithParent = true,
            }, ct).ConfigureAwait(false);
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

    private static bool IsExecutableOnPath(string name)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return false;
        }

        var ext = OperatingSystem.IsWindows() ? ".exe" : string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir, name + ext)))
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                // Ignore malformed PATH entries.
            }
        }

        return false;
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
