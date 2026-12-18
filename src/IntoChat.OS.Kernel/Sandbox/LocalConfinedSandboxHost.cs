using System.Collections.Concurrent;
using System.Security.Cryptography;
using IntoChat.OS.Host.Execution;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Sandbox;

/// <summary>
/// Spawns and supervises a confined out-of-process <c>IntoChat.OS.Sandbox</c> Kestrel HTTP worker
/// on a dynamic loopback port when <see cref="SandboxOptions.Url"/> is empty and local execution
/// is enabled. Enforces sanitized environment (zero host secrets), OS process/memory confinement
/// via <see cref="IConfinedProcessRunner"/>, per-session enroll keys, and temp-dir purge on dispose.
/// </summary>
internal sealed class LocalConfinedSandboxHost(
    IOptions<SandboxOptions> options,
    IServiceProvider services,
    ILogger logger,
    IConfinedProcessRunner? confinedProcessRunner = null,
    ILoggerFactory? loggerFactory = null,
    TimeProvider? timeProvider = null) : IAsyncDisposable
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _timeProvider = timeProvider ?? services.GetService<TimeProvider>() ?? TimeProvider.System;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private LocalWorkerSession? _session;
    private int _disposed;

    internal ConfinementMode? ActiveConfinementMode => _session?.EffectiveMode;
    internal string? ActiveTempDirectory => _session?.TempDirectory;
    internal string? ActiveWorkingDirectory => _session?.WorkingDirectory;
    internal string? ActiveWorkerUrl => _session?.WorkerUrl;

    internal bool TryGetActiveEndpoint(out LocalSandboxEndpoint endpoint)
    {
        if (_session is { HasExited: false } active && !string.IsNullOrWhiteSpace(active.WorkerUrl))
        {
            endpoint = new LocalSandboxEndpoint(active.WorkerUrl, active.EnrollKey);
            return true;
        }

        endpoint = default!;
        return false;
    }

    internal async Task<LocalSandboxEndpoint> EnsureStartedAsync(
        string? kernelCallbackUrl,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var current = _session;
        if (current is not null && !current.HasExited)
        {
            return new LocalSandboxEndpoint(current.WorkerUrl, current.EnrollKey);
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_session is not null && !_session.HasExited)
            {
                return new LocalSandboxEndpoint(_session.WorkerUrl, _session.EnrollKey);
            }

            if (_session is { } stale)
            {
                _session = null;
                await stale.DisposeAsync().ConfigureAwait(false);
            }

            var resolvedAssemblyPath = ResolveAssemblyPath(options.Value.UnitHostAssemblyPath);
            var assemblyPath = StageShadowAssembly(resolvedAssemblyPath);
            var sandboxDir = Path.GetDirectoryName(assemblyPath) ?? AppContext.BaseDirectory;
            var baseContractsDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var contractsDir = File.Exists(Path.Combine(baseContractsDir, "DigitalBrain.dll"))
                ? baseContractsDir
                : sandboxDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var runner = ResolveConfinedProcessRunner();
            var enrollKey = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var workspaceRoots = ResolveConfiguredRoslynRoots();

            var started = await LocalWorkerSession.StartAsync(
                assemblyPath,
                contractsDir,
                enrollKey,
                kernelCallbackUrl,
                runner,
                logger,
                _timeProvider,
                cancellationToken,
                workspaceRoots).ConfigureAwait(false);
            _session = started;
            return new LocalSandboxEndpoint(started.WorkerUrl, started.EnrollKey);
        }
        finally
        {
            _lock.Release();
        }
    }

    internal IConfinedProcessRunner ResolveConfinedProcessRunner()
    {
        if (confinedProcessRunner is not null)
        {
            return confinedProcessRunner;
        }

        if (services.GetService<IConfinedProcessRunner>() is { } registered)
        {
            return registered;
        }

        return ConfinedProcessRunners.ForCurrentPlatform(loggerFactory);
    }

    private string[] ResolveConfiguredRoslynRoots()
    {
        var roslynOpts = services.GetService<IOptions<IntoChat.OS.Modules.Microsoft.Roslyn.RoslynModuleOptions>>()?.Value;
        if (roslynOpts is null)
        {
            return [];
        }

        var roots = new List<string>();
        foreach (var r in roslynOpts.AllowedRoots)
        {
            if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            {
                roots.Add(Path.GetFullPath(r));
            }
        }

        foreach (var r in roslynOpts.Repositories.Values)
        {
            if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            {
                roots.Add(Path.GetFullPath(r));
            }
        }

        if (!string.IsNullOrWhiteSpace(roslynOpts.SolutionPath))
        {
            var slnDir = Directory.Exists(roslynOpts.SolutionPath)
                ? Path.GetFullPath(roslynOpts.SolutionPath)
                : Path.GetDirectoryName(Path.GetFullPath(roslynOpts.SolutionPath));
            if (!string.IsNullOrWhiteSpace(slnDir) && Directory.Exists(slnDir))
            {
                roots.Add(slnDir);
            }
        }

        return [.. roots.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)];
    }

    internal static ConfinementSpec BuildConfinementSpec(
        LocalSandboxLaunchCommand command,
        string assemblyPath,
        string contractsDirectory,
        string sessionWorkingDirectory,
        string enrollKey,
        string? kernelCallbackUrl = null,
        string? sandboxId = null,
        bool? isWindows = null,
        IReadOnlyList<string>? workspaceRoots = null)
        => LocalWorkerSession.BuildConfinementSpec(
            command,
            assemblyPath,
            contractsDirectory,
            sessionWorkingDirectory,
            enrollKey,
            kernelCallbackUrl,
            sandboxId,
            isWindows,
            workspaceRoots);

    /// <summary>
    /// Resolves the command line for launching <c>IntoChat.OS.Sandbox</c> (via UDS on POSIX or dynamic loopback on Windows).
    /// Prefers the bundled native apphost when present; falls back to <c>dotnet exec &lt;dll&gt;</c> otherwise.
    /// </summary>
    internal static LocalSandboxLaunchCommand ResolveLaunchCommand(
        string assemblyPath,
        string contractsDirectory,
        bool? isWindows = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var windows = isWindows ?? OperatingSystem.IsWindows();
        var arguments = new List<string>(6);
        string fileName;

        if (TryResolveApphostExecutable(assemblyPath, windows, out var apphostPath))
        {
            fileName = apphostPath;
        }
        else
        {
            fileName = ResolveDotNetExecutable();
            arguments.Add("exec");
            arguments.Add(assemblyPath);
        }

        if (windows)
        {
            arguments.Add("--urls");
            arguments.Add("http://127.0.0.1:0");
        }

        if (!string.IsNullOrWhiteSpace(contractsDirectory))
        {
            arguments.Add("--contracts-dir");
            arguments.Add(contractsDirectory);
        }

        return new LocalSandboxLaunchCommand(fileName, [.. arguments]);
    }

    internal static string ResolveAssemblyPath(string? configuredPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            if (File.Exists(configuredPath))
            {
                return Path.GetFullPath(configuredPath);
            }

            throw new FileNotFoundException($"Configured UnitHostAssemblyPath '{configuredPath}' was not found.", configuredPath);
        }

        var baseDir = AppContext.BaseDirectory;
        var nativeBinaryName = OperatingSystem.IsWindows() ? "IntoChat.OS.Sandbox.exe" : "IntoChat.OS.Sandbox";
        string[] nativeCandidates =
        [
            Path.Combine(baseDir, nativeBinaryName),
            Path.Combine(baseDir, "unithost", nativeBinaryName),
            Path.Combine(baseDir, "..", "unithost", nativeBinaryName),
            Path.Combine(baseDir, "sandbox", nativeBinaryName),
            Path.Combine(baseDir, "..", "sandbox", nativeBinaryName),
        ];
        foreach (var native in nativeCandidates)
        {
            if (File.Exists(native))
            {
                return Path.GetFullPath(native);
            }
        }

        string[] relativeCandidates =
        [
            Path.Combine(baseDir, "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "unithost", "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "..", "unithost", "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "sandbox", "IntoChat.OS.Sandbox.dll"),
            Path.Combine(baseDir, "..", "sandbox", "IntoChat.OS.Sandbox.dll"),
        ];
        foreach (var rel in relativeCandidates)
        {
            if (HasValidRuntimeConfig(rel))
            {
                return Path.GetFullPath(rel);
            }
        }

        var current = new DirectoryInfo(baseDir);
        for (var depth = 0; depth < 8 && current is not null; depth++, current = current.Parent)
        {
            string[] candidates =
            [
                Path.Combine(current.FullName, "artifacts", "bin", "IntoChat.OS.Sandbox", "release", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "artifacts", "bin", "IntoChat.OS.Sandbox", "debug", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "src", "IntoChat.OS.Sandbox", "bin", "Release", "net11.0", "IntoChat.OS.Sandbox.dll"),
                Path.Combine(current.FullName, "src", "IntoChat.OS.Sandbox", "bin", "Debug", "net11.0", "IntoChat.OS.Sandbox.dll"),
            ];

            foreach (var candidate in candidates)
            {
                if (HasValidRuntimeConfig(candidate))
                {
                    return candidate;
                }
            }
        }

        throw new FileNotFoundException(
            $"Could not locate IntoChat.OS.Sandbox.dll with a valid .runtimeconfig.json starting from '{baseDir}'.");
    }

    internal static string NewOperationId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// Stages <c>IntoChat.OS.Sandbox</c> binaries into an immutable content-fingerprinted shadow directory
    /// so running sandbox workers never hold Windows <c>MSB3027</c> file locks on <c>artifacts/bin/</c> during <c>dotnet build</c>.
    /// </summary>
    internal static string StageShadowAssembly(string assemblyPath, string? shadowRoot = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var fullAssemblyPath = Path.GetFullPath(assemblyPath);
        var sourceDir = Path.GetDirectoryName(fullAssemblyPath);
        if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir) || !File.Exists(fullAssemblyPath))
        {
            return fullAssemblyPath;
        }

        var info = new FileInfo(fullAssemblyPath);
        var fingerprintInput = $"{info.Name}|{info.Length}|{info.LastWriteTimeUtc.Ticks}";
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fingerprintInput)))[..12];

        var root = string.IsNullOrWhiteSpace(shadowRoot)
            ? Path.Combine(Path.GetTempPath(), "intochat-sandbox", "shadow")
            : Path.GetFullPath(shadowRoot);
        var targetDir = Path.Combine(root, "rev-" + fingerprint);
        var targetAssemblyPath = Path.Combine(targetDir, info.Name);

        if (!File.Exists(targetAssemblyPath))
        {
            CopyDirectoryForShadow(sourceDir, targetDir);
        }

        return File.Exists(targetAssemblyPath) ? targetAssemblyPath : fullAssemblyPath;
    }

    private static void CopyDirectoryForShadow(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var dest = Path.Combine(targetDir, Path.GetFileName(file));
            if (File.Exists(dest))
            {
                continue;
            }

            try
            {
                File.Copy(file, dest, overwrite: false);
            }
            catch (IOException) when (File.Exists(dest))
            {
                // Another worker concurrently populated the same immutable shadow file.
            }
        }

        foreach (var subDir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.TopDirectoryOnly))
        {
            var name = Path.GetFileName(subDir);
            CopyDirectoryForShadow(subDir, Path.Combine(targetDir, name));
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_session is { } session)
            {
                _session = null;
                await session.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lock.Release();
            _lock.Dispose();
        }
    }

    private static bool HasValidRuntimeConfig(string dllPath)
        => File.Exists(dllPath) && File.Exists(Path.ChangeExtension(dllPath, ".runtimeconfig.json"));

    private static bool TryResolveApphostExecutable(string assemblyOrExecutablePath, bool isWindows, out string executablePath)
    {
        var extension = Path.GetExtension(assemblyOrExecutablePath);
        if (!string.Equals(extension, ".dll", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(assemblyOrExecutablePath))
            {
                executablePath = Path.GetFullPath(assemblyOrExecutablePath);
                return true;
            }

            executablePath = string.Empty;
            return false;
        }

        var directory = Path.GetDirectoryName(assemblyOrExecutablePath);
        var baseName = Path.GetFileNameWithoutExtension(assemblyOrExecutablePath);
        if (!string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(baseName))
        {
            var candidate = Path.Combine(directory, isWindows ? baseName + ".exe" : baseName);
            if (File.Exists(candidate))
            {
                executablePath = Path.GetFullPath(candidate);
                return true;
            }
        }

        executablePath = string.Empty;
        return false;
    }

    private static string ResolveDotNetExecutable()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath)
            && string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            var candidate = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return "dotnet";
    }

    private sealed class LocalWorkerSession : IAsyncDisposable
    {
        private readonly ConfinedProcessSession _session;
        private readonly string _workingDirectory;
        private readonly ILogger _logger;
        private readonly TimeProvider _timeProvider;
        private readonly TaskCompletionSource<string> _listeningTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ConcurrentQueue<string> _recentOutput = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _stdoutTask;
        private readonly Task _stderrTask;
        private int _disposed;

        private LocalWorkerSession(
            ConfinedProcessSession session,
            string workingDirectory,
            string enrollKey,
            ILogger logger,
            TimeProvider timeProvider)
        {
            _session = session;
            _workingDirectory = workingDirectory;
            EnrollKey = enrollKey;
            _logger = logger;
            _timeProvider = timeProvider;
            _stdoutTask = Task.Run(() => ReadStreamLoopAsync(_session.StandardOutput, isStdout: true, _cts.Token));
            _stderrTask = Task.Run(() => ReadStreamLoopAsync(_session.StandardError, isStdout: false, _cts.Token));
        }

        public string EnrollKey { get; }
        public string WorkerUrl { get; private set; } = string.Empty;
        public ConfinementMode EffectiveMode => _session.EffectiveMode;
        public string TempDirectory => _session.TempDirectory;
        public string WorkingDirectory => _workingDirectory;
        public bool HasExited => _session.HasExited;

        internal static ConfinementSpec BuildConfinementSpec(
            LocalSandboxLaunchCommand command,
            string assemblyPath,
            string contractsDirectory,
            string sessionWorkingDirectory,
            string enrollKey,
            string? kernelCallbackUrl = null,
            string? sandboxId = null,
            bool? isWindows = null,
            IReadOnlyList<string>? workspaceRoots = null)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
            ArgumentException.ThrowIfNullOrWhiteSpace(sessionWorkingDirectory);
            ArgumentException.ThrowIfNullOrWhiteSpace(enrollKey);

            var windows = isWindows ?? OperatingSystem.IsWindows();
            var readOnlyPaths = new List<string>();
            var readWritePaths = new List<string>();
            var assemblyDir = Path.GetDirectoryName(Path.GetFullPath(assemblyPath));
            if (!string.IsNullOrWhiteSpace(assemblyDir) && Directory.Exists(assemblyDir))
            {
                readOnlyPaths.Add(assemblyDir);
            }

            var cleanEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["SANDBOX_ENROLL_KEY"] = enrollKey,
            };

            if (windows)
            {
                cleanEnvironment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            }
            else
            {
                var socketDir = Path.Combine(Path.GetFullPath(sessionWorkingDirectory), "ipc");
                if (OperatingSystem.IsWindows())
                {
                    Directory.CreateDirectory(socketDir);
                }
                else
                {
                    const UnixFileMode ownerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
                    Directory.CreateDirectory(socketDir, ownerDir);
                    File.SetUnixFileMode(socketDir, ownerDir);
                }

                cleanEnvironment["SANDBOX_UNIX_SOCKET"] = Path.Combine(socketDir, "worker.sock");
                readWritePaths.Add(socketDir);
            }

            if (!string.IsNullOrWhiteSpace(contractsDirectory))
            {
                var fullContractsDir = Path.GetFullPath(contractsDirectory);
                if (Directory.Exists(fullContractsDir))
                {
                    cleanEnvironment["SANDBOX_CONTRACTS_DIR"] = fullContractsDir;
                    if (!readOnlyPaths.Contains(fullContractsDir, StringComparer.OrdinalIgnoreCase))
                    {
                        readOnlyPaths.Add(fullContractsDir);
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(kernelCallbackUrl))
            {
                cleanEnvironment["SANDBOX_KERNEL_URL"] = kernelCallbackUrl;
                if (IntoChat.OS.Host.Http.UnixSocketReadinessProbe.TryExtractSocketPath(kernelCallbackUrl, out var edgeSocketPath))
                {
                    cleanEnvironment["SANDBOX_KERNEL_UDS"] = edgeSocketPath;
                    var edgeDir = Path.GetDirectoryName(edgeSocketPath);
                    if (!string.IsNullOrWhiteSpace(edgeDir)
                        && !readWritePaths.Contains(edgeDir, StringComparer.OrdinalIgnoreCase))
                    {
                        // connecting to a Unix Domain Socket requires write permission on the socket inode / bind-mounted dir.
                        readWritePaths.Add(edgeDir);
                    }
                }
            }

            var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrWhiteSpace(dotnetRoot) && Directory.Exists(dotnetRoot))
            {
                var fullDotnetRoot = Path.GetFullPath(dotnetRoot);
                cleanEnvironment["DOTNET_ROOT"] = fullDotnetRoot;
                if (!readOnlyPaths.Contains(fullDotnetRoot, StringComparer.OrdinalIgnoreCase))
                {
                    readOnlyPaths.Add(fullDotnetRoot);
                }
            }

            if (workspaceRoots is { Count: > 0 })
            {
                var mountedWorkspaceRoots = new List<string>(workspaceRoots.Count);
                foreach (var rawRoot in workspaceRoots)
                {
                    if (string.IsNullOrWhiteSpace(rawRoot) || !Directory.Exists(rawRoot))
                    {
                        continue;
                    }

                    var fullRoot = Path.GetFullPath(rawRoot);
                    mountedWorkspaceRoots.Add(fullRoot);
                    if (!readWritePaths.Contains(fullRoot, StringComparer.OrdinalIgnoreCase))
                    {
                        readWritePaths.Add(fullRoot);
                    }
                }

                if (mountedWorkspaceRoots.Count > 0)
                {
                    cleanEnvironment["SANDBOX_WORKSPACE_ROOTS"] = string.Join(Path.PathSeparator, mountedWorkspaceRoots);
                }
            }

            var isTcpCallback = !string.IsNullOrWhiteSpace(kernelCallbackUrl)
                && !IntoChat.OS.Host.Http.UnixSocketReadinessProbe.TryExtractSocketPath(kernelCallbackUrl, out _);

            var maxMemBytes = workspaceRoots is { Count: > 0 }
                ? 4096L * 1024 * 1024
                : 1024L * 1024 * 1024;

            return new ConfinementSpec(
                SandboxId: string.IsNullOrWhiteSpace(sandboxId)
                    ? "sandbox-" + Guid.NewGuid().ToString("N")[..12]
                    : sandboxId,
                ExecutablePath: command.FileName,
                Arguments: command.Arguments,
                WorkingDirectory: sessionWorkingDirectory,
                ReadOnlyPaths: readOnlyPaths,
                ReadWritePaths: readWritePaths,
                CleanEnvironment: cleanEnvironment,
                Network: windows || isTcpCallback
                    ? NetworkPolicy.LoopbackOnly
                    : NetworkPolicy.None, // Enforces bwrap --unshare-net when using UDS edge callback (zero NICs, zero /etc/resolv.conf)
                MaxMemoryBytes: maxMemBytes,
                MaxProcesses: 16,
                PreferAppContainer: false,
                UseLessPrivilegedAppContainer: false);
        }

        public static async Task<LocalWorkerSession> StartAsync(
            string assemblyPath,
            string contractsDirectory,
            string enrollKey,
            string? kernelCallbackUrl,
            IConfinedProcessRunner runner,
            ILogger logger,
            TimeProvider timeProvider,
            CancellationToken cancellationToken,
            IReadOnlyList<string>? workspaceRoots = null)
        {
            var sandboxId = "sandbox-" + Guid.NewGuid().ToString("N")[..12];
            var sessionWorkingDirectory = Path.Combine(Path.GetTempPath(), "intochat-sandbox", sandboxId);
            Directory.CreateDirectory(sessionWorkingDirectory);

            LocalWorkerSession? worker = null;
            try
            {
                var launchCommand = ResolveLaunchCommand(assemblyPath, contractsDirectory);
                var spec = BuildConfinementSpec(
                    launchCommand,
                    assemblyPath,
                    contractsDirectory,
                    sessionWorkingDirectory,
                    enrollKey,
                    kernelCallbackUrl,
                    sandboxId,
                    workspaceRoots: workspaceRoots);

                var processSession = runner.StartSession(spec);
                logger.LogInformation(
                    "Started confined local IntoChat.OS.Sandbox worker (PID={ProcessId}, Mode={ConfinementMode}, SandboxId={SandboxId}).",
                    processSession.ProcessId,
                    processSession.EffectiveMode,
                    sandboxId);

                worker = new LocalWorkerSession(processSession, sessionWorkingDirectory, enrollKey, logger, timeProvider);

                using var startupCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                startupCts.CancelAfter(StartupTimeout);
                worker.WorkerUrl = await worker._listeningTcs.Task.WaitAsync(startupCts.Token).ConfigureAwait(false);
                return worker;
            }
            catch
            {
                if (worker is not null)
                {
                    await worker.DisposeAsync().ConfigureAwait(false);
                }
                else
                {
                    await TryDeleteWorkingDirectoryAsync(sessionWorkingDirectory, logger, timeProvider).ConfigureAwait(false);
                }

                throw;
            }
        }

        private async Task ReadStreamLoopAsync(StreamReader reader, bool isStdout, CancellationToken cancellationToken)
        {
            try
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    if (string.IsNullOrWhiteSpace(line))
                    {
                        continue;
                    }

                    RecordLine(line);

                    if (isStdout && TryExtractListeningUrl(line, out var listeningUrl))
                    {
                        _listeningTcs.TrySetResult(listeningUrl);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception error)
            {
                _logger.LogDebug(error, "Local sandbox worker output reader stopped.");
            }
            finally
            {
                if (isStdout && !_listeningTcs.Task.IsCompleted)
                {
                    var tail = string.Join(" | ", _recentOutput);
                    var message = string.IsNullOrWhiteSpace(tail)
                        ? $"Local IntoChat.OS.Sandbox worker exited before listening (mode={_session.EffectiveMode}, exitCode={_session.ExitCode})."
                        : $"Local IntoChat.OS.Sandbox worker exited before listening (mode={_session.EffectiveMode}, exitCode={_session.ExitCode}): {tail}";
                    _listeningTcs.TrySetException(new InvalidOperationException(message));
                }
            }
        }

        private void RecordLine(string line)
        {
            _recentOutput.Enqueue(line);
            while (_recentOutput.Count > 12)
            {
                _recentOutput.TryDequeue(out _);
            }

            _logger.LogDebug("[LocalSandbox] {Line}", line);
        }

        private static bool TryExtractListeningUrl(string line, out string url)
        {
            const string marker = "SANDBOX_LISTENING=";
            var trimmed = line.Trim();
            if (trimmed.StartsWith(marker, StringComparison.Ordinal))
            {
                var candidate = trimmed[marker.Length..].Trim().TrimEnd('/');
                if (IntoChat.OS.Host.Http.UnixSocketReadinessProbe.TryExtractSocketPath(candidate, out var markerSock))
                {
                    url = IntoChat.OS.Host.Http.UnixSocketReadinessProbe.ToUnixUri(markerSock);
                    return true;
                }

                if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
                {
                    url = NormalizeLoopback(candidate);
                    return true;
                }
            }

            const string kestrelPrefix = "Now listening on: ";
            var kestrelIdx = trimmed.IndexOf(kestrelPrefix, StringComparison.OrdinalIgnoreCase);
            if (kestrelIdx >= 0)
            {
                var candidate = trimmed[(kestrelIdx + kestrelPrefix.Length)..].Trim().TrimEnd('/');
                if (IntoChat.OS.Host.Http.UnixSocketReadinessProbe.TryExtractSocketPath(candidate, out var kestrelSock))
                {
                    url = IntoChat.OS.Host.Http.UnixSocketReadinessProbe.ToUnixUri(kestrelSock);
                    return true;
                }

                if (Uri.TryCreate(candidate, UriKind.Absolute, out _))
                {
                    url = NormalizeLoopback(candidate);
                    return true;
                }
            }

            url = string.Empty;
            return false;
        }

        private static string NormalizeLoopback(string rawUrl)
            => rawUrl
                .Replace("://0.0.0.0:", "://127.0.0.1:", StringComparison.Ordinal)
                .Replace("://[::]:", "://127.0.0.1:", StringComparison.Ordinal)
                .Replace("://+:", "://127.0.0.1:", StringComparison.Ordinal)
                .Replace("://*:", "://127.0.0.1:", StringComparison.Ordinal);

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _listeningTcs.TrySetCanceled();
            await _cts.CancelAsync().ConfigureAwait(false);

            if (!HasExited)
            {
                try
                {
                    _session.Kill();
                }
                catch (Exception killError)
                {
                    _logger.LogDebug(killError, "Kill during local sandbox worker shutdown.");
                }
            }

            try
            {
                await Task.WhenAll(_stdoutTask, _stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                _logger.LogDebug(error, "Waiting on local sandbox worker stream readers during dispose.");
            }

            await _session.DisposeAsync().ConfigureAwait(false);
            await TryDeleteWorkingDirectoryAsync(_workingDirectory, _logger, _timeProvider).ConfigureAwait(false);
            _cts.Dispose();
        }

        private static async ValueTask TryDeleteWorkingDirectoryAsync(string directory, ILogger logger, TimeProvider timeProvider)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return;
            }

            for (var attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (!Directory.Exists(directory))
                    {
                        return;
                    }

                    Directory.Delete(directory, recursive: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (attempt == 4)
                    {
                        logger.LogWarning(ex, "Could not recursively delete local sandbox working directory {WorkingDirectory}.", directory);
                        return;
                    }

                    await Task.Delay(TimeSpan.FromMilliseconds(25 * (attempt + 1)), timeProvider).ConfigureAwait(false);
                }
            }
        }
    }
}

internal sealed record LocalSandboxEndpoint(string WorkerUrl, string EnrollKey);

internal sealed record LocalSandboxLaunchCommand(string FileName, string[] Arguments);
