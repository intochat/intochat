using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Host.Boot;

public sealed record SupervisedDaemonSpec(
    string Name,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    IReadOnlyDictionary<string, string> ExtraEnvironment,
    bool RespawnOnCrash = true,
    int InitialBackoffMs = 50,
    int MaxBackoffMs = 2000);

public interface IDaemonProcessLauncher
{
    IDaemonProcessHandle Spawn(SupervisedDaemonSpec spec, IReadOnlyDictionary<string, string> scrubbedEnvironment);
}

public interface IDaemonProcessHandle : IAsyncDisposable
{
    int ProcessId { get; }
    bool HasExited { get; }
    Task<int> WaitForExitAsync(CancellationToken ct);
    void StopGracefully();
}

/// <summary>
/// <c>PID 1</c> child service supervisor orchestrating 3-mode boot (<c>ephemeral</c>, <c>portable</c>,
/// <c>installed</c>, <c>installer</c>) across <c>pipewire</c>, <c>iwd</c>, and <c>intochat_drm_shell</c> (#945).
/// <list type="bullet">
/// <item>Respawns <c>intochat_drm_shell</c> within <c>&lt; 250ms</c> on UI crash without restarting <c>PID 1</c> or dropping active Orleans grains.</item>
/// <item>Passes <c>INTOCHAT_BOOT_MODE=installer</c> and <c>INTOCHAT_INITIAL_APP=app.installer</c> in Mode C so the installer opens full-stage on boot.</item>
/// <item>Scrubs ambient environment variables through <see cref="ChildEnvironmentPolicy"/> and registers direct child PIDs with <see cref="Pid1SignalAndShutdownSupervisor"/>.</item>
/// </list>
/// </summary>
public sealed class Pid1DaemonSupervisor : IHostedService, IAsyncDisposable
{
    private readonly KernelCmdline _cmdline;
    private readonly string _udsSocketPath;
    private readonly Pid1SignalAndShutdownSupervisor _signalSupervisor;
    private readonly IDaemonProcessLauncher _launcher;
    private readonly ILogger _logger;
    private readonly List<SupervisedDaemonSpec> _specs;
    private readonly List<Task> _supervisionLoops = [];
    private readonly List<IDaemonProcessHandle> _activeHandles = [];
    private readonly Lock _gate = new();
    private CancellationTokenSource? _cts;
    private int _shellRespawnCount;

    public Pid1DaemonSupervisor(
        KernelCmdline cmdline,
        Pid1SignalAndShutdownSupervisor signalSupervisor,
        string udsSocketPath = "/run/intochat/kernel.sock",
        IDaemonProcessLauncher? launcher = null,
        IReadOnlyList<SupervisedDaemonSpec>? customSpecs = null,
        ILogger<Pid1DaemonSupervisor>? logger = null)
    {
        _cmdline = cmdline ?? throw new ArgumentNullException(nameof(cmdline));
        _signalSupervisor = signalSupervisor ?? throw new ArgumentNullException(nameof(signalSupervisor));
        ArgumentException.ThrowIfNullOrWhiteSpace(udsSocketPath);
        _udsSocketPath = udsSocketPath;
        _launcher = launcher ?? NullOrPosixDaemonLauncher.Instance;
        _logger = (ILogger?)logger ?? NullLogger<Pid1DaemonSupervisor>.Instance;
        _specs = customSpecs is not null ? [.. customSpecs] : [.. BuildDefaultSpecs(_cmdline, _udsSocketPath)];
    }

    public int ShellRespawnCount => Volatile.Read(ref _shellRespawnCount);

    public IReadOnlyList<SupervisedDaemonSpec> ConfiguredSpecs => _specs;

    public const string CompartmentsDataRoot = "/var/lib/intochat/compartments";
    public const string CompartmentsRuntimeDir = "/run/intochat/compartments";
    public const string CompartmentRuntimeDaemonName = "compartment_runtime";

    public static IReadOnlyList<SupervisedDaemonSpec> BuildDefaultSpecs(KernelCmdline cmdline, string udsSocketPath)
    {
        ArgumentNullException.ThrowIfNull(cmdline);
        var modeToken = cmdline.Mode.ToToken();
        var slotToken = string.IsNullOrWhiteSpace(cmdline.ActiveSlot) ? "a" : cmdline.ActiveSlot;

        var shellEnv = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["INTOCHAT_OS_BARE_METAL"] = "1",
            ["INTOCHAT_BOOT_MODE"] = modeToken,
            ["INTOCHAT_ACTIVE_SLOT"] = slotToken.ToUpperInvariant(),
            ["INTOCHAT_OS_SOCKET"] = udsSocketPath,
            ["XDG_RUNTIME_DIR"] = "/run/intochat/shell",
        };

        if (cmdline.Mode == SovereignBootMode.Installer)
        {
            shellEnv["INTOCHAT_INITIAL_APP"] = "app.installer";
        }

        var compartmentEnv = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["HOME"] = CompartmentsDataRoot,
            ["XDG_RUNTIME_DIR"] = CompartmentsRuntimeDir,
            ["PROJECTS_ROOT"] = $"{CompartmentsDataRoot}/projects",
            ["STATE_DIR"] = $"{CompartmentsDataRoot}/state",
            ["DEVCONTAINER_ORCHESTRATOR_SOCKET"] = $"{CompartmentsRuntimeDir}/orchestrator.sock",
            ["INTOCHAT_COMPARTMENT_ROOTLESS"] = "1",
            ["INTOCHAT_BOOT_MODE"] = modeToken,
        };

        return
        [
            new SupervisedDaemonSpec(
                Name: "pipewire",
                ExecutablePath: "/usr/bin/pipewire",
                Arguments: [],
                ExtraEnvironment: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["XDG_RUNTIME_DIR"] = "/run/intochat/shell",
                }),
            new SupervisedDaemonSpec(
                Name: "iwd",
                ExecutablePath: "/usr/libexec/iwd",
                Arguments: [],
                ExtraEnvironment: new Dictionary<string, string>(StringComparer.Ordinal)),
            new SupervisedDaemonSpec(
                Name: CompartmentRuntimeDaemonName,
                ExecutablePath: "/usr/lib/intochat/compartments/devcontainer-orchestrator",
                Arguments: ["daemon", "--rootless", $"--state-dir={CompartmentsDataRoot}/state", $"--projects-root={CompartmentsDataRoot}/projects", $"--socket={CompartmentsRuntimeDir}/orchestrator.sock"],
                ExtraEnvironment: compartmentEnv,
                RespawnOnCrash: true,
                InitialBackoffMs: 100,
                MaxBackoffMs: 2000),
            new SupervisedDaemonSpec(
                Name: "intochat_drm_shell",
                ExecutablePath: "/usr/lib/intochat/shell/intochat_drm_shell",
                Arguments: ["--bundle=/usr/lib/intochat/shell", $"--socket={udsSocketPath}"],
                ExtraEnvironment: shellEnv,
                RespawnOnCrash: true,
                InitialBackoffMs: 25,
                MaxBackoffMs: 200),
        ];
    }

    public static IReadOnlyDictionary<string, string> BuildScrubbedDaemonEnvironment(SupervisedDaemonSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var clean = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["PATH"] = "/usr/lib/intochat:/usr/sbin:/usr/bin:/sbin:/bin",
            ["HOME"] = "/run/intochat/shell",
            ["TMPDIR"] = "/tmp",
            ["LANG"] = "C.UTF-8",
        };

        foreach (var (k, v) in spec.ExtraEnvironment)
        {
            if (!ChildEnvironmentPolicy.IsBlockedSecretVariableName(k))
            {
                clean[k] = v;
            }
        }

        return clean;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _cts.Token;

        foreach (var spec in _specs)
        {
            _supervisionLoops.Add(Task.Run(() => SuperviseLoopAsync(spec, token), CancellationToken.None));
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        IDaemonProcessHandle[] snapshot;
        lock (_gate)
        {
            snapshot = [.. _activeHandles];
        }

        // Stop DRM shell first so UI disconnects cleanly before audio/Wi-Fi tear down.
        for (var i = snapshot.Length - 1; i >= 0; i--)
        {
            snapshot[i].StopGracefully();
        }

        try
        {
            await Task.WhenAll(_supervisionLoops).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected on shutdown timeout.
        }
    }

    private async Task SuperviseLoopAsync(SupervisedDaemonSpec spec, CancellationToken ct)
    {
        var scrubbedEnv = BuildScrubbedDaemonEnvironment(spec);
        var backoffMs = Math.Max(0, spec.InitialBackoffMs);
        var firstLaunch = true;

        while (!ct.IsCancellationRequested)
        {
            if (!firstLaunch)
            {
                if (string.Equals(spec.Name, "intochat_drm_shell", StringComparison.Ordinal))
                {
                    Interlocked.Increment(ref _shellRespawnCount);
                }

                if (backoffMs > 0)
                {
                    try
                    {
                        await Task.Delay(backoffMs, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }

                backoffMs = Math.Min(spec.MaxBackoffMs, Math.Max(spec.InitialBackoffMs, backoffMs * 2));
            }

            firstLaunch = false;
            IDaemonProcessHandle handle;
            try
            {
                handle = _launcher.Spawn(spec, scrubbedEnv);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "PID 1 daemon '{Daemon}' failed to spawn; retrying.", spec.Name);
                if (!spec.RespawnOnCrash)
                {
                    break;
                }

                continue;
            }

            using var pidLease = _signalSupervisor.TrackManagedChildPid(handle.ProcessId);
            lock (_gate)
            {
                _activeHandles.Add(handle);
            }

            try
            {
                _ = await handle.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                handle.StopGracefully();
                break;
            }
            finally
            {
                lock (_gate)
                {
                    _activeHandles.Remove(handle);
                }

                await handle.DisposeAsync().ConfigureAwait(false);
            }

            if (!spec.RespawnOnCrash || ct.IsCancellationRequested)
            {
                break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        _cts?.Dispose();
    }

    private sealed class NullOrPosixDaemonLauncher : IDaemonProcessLauncher
    {
        public static NullOrPosixDaemonLauncher Instance { get; } = new();

        public IDaemonProcessHandle Spawn(SupervisedDaemonSpec spec, IReadOnlyDictionary<string, string> scrubbedEnvironment)
        {
            if (!OperatingSystem.IsLinux() || !File.Exists(spec.ExecutablePath))
            {
                return new IdleDaemonHandle();
            }

            var psi = new System.Diagnostics.ProcessStartInfo(spec.ExecutablePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in spec.Arguments)
            {
                psi.ArgumentList.Add(arg);
            }

            psi.Environment.Clear();
            ChildEnvironmentPolicy.Scrub(psi);
            foreach (var (k, v) in scrubbedEnvironment)
            {
                psi.Environment[k] = v;
            }

            var proc = System.Diagnostics.Process.Start(psi)
                ?? throw new InvalidOperationException($"Could not start PID 1 child '{spec.ExecutablePath}'.");
            return new RealDaemonHandle(proc);
        }

        private sealed class IdleDaemonHandle : IDaemonProcessHandle
        {
            public int ProcessId => 0;
            public bool HasExited => false;
            public async Task<int> WaitForExitAsync(CancellationToken ct)
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
                return 0;
            }

            public void StopGracefully() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        private sealed class RealDaemonHandle(System.Diagnostics.Process proc) : IDaemonProcessHandle
        {
            public int ProcessId => proc.Id;
            public bool HasExited => proc.HasExited;
            public async Task<int> WaitForExitAsync(CancellationToken ct)
            {
                await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                return proc.ExitCode;
            }

            public void StopGracefully()
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(entireProcessTree: true);
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            public ValueTask DisposeAsync()
            {
                StopGracefully();
                proc.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
