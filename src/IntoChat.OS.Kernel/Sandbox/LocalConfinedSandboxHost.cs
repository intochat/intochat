using System.Security.Cryptography;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Microsoft.Roslyn;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IntoChat.OS.Kernel.Sandbox;

internal sealed class LocalConfinedSandboxHost(
    IOptions<SandboxOptions> options,
    IServiceProvider services,
    ILogger logger,
    IConfinedProcessRunner? confinedProcessRunner = null,
    ILoggerFactory? loggerFactory = null,
    TimeProvider? timeProvider = null) : IAsyncDisposable
{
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

    internal async Task<LocalSandboxEndpoint> EnsureStartedAsync(string? kernelCallbackUrl, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (_session is { HasExited: false } current) { return new LocalSandboxEndpoint(current.WorkerUrl, current.EnrollKey); }
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_session is { HasExited: false } active) { return new LocalSandboxEndpoint(active.WorkerUrl, active.EnrollKey); }
            if (_session is { } stale) { _session = null; await stale.DisposeAsync().ConfigureAwait(false); }
            return await StartNewSessionAsync(kernelCallbackUrl, cancellationToken).ConfigureAwait(false);
        }
        finally { _ = _lock.Release(); }
    }

    private async Task<LocalSandboxEndpoint> StartNewSessionAsync(string? kernelCallbackUrl, CancellationToken cancellationToken)
    {
        var assemblyPath = SandboxShadowStager.StageShadowAssembly(ResolveAssemblyPath(options.Value.UnitHostAssemblyPath));
        var sandboxDir = Path.GetDirectoryName(assemblyPath) ?? AppContext.BaseDirectory;
        var baseContractsDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var contractsDir = File.Exists(Path.Combine(baseContractsDir, "DigitalBrain.dll"))
            ? baseContractsDir
            : sandboxDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var started = await LocalWorkerSession.StartAsync(
            assemblyPath, contractsDir, Convert.ToHexString(RandomNumberGenerator.GetBytes(24)), kernelCallbackUrl,
            ResolveConfinedProcessRunner(), logger, _timeProvider, cancellationToken, ResolveConfiguredRoslynRoots()).ConfigureAwait(false);
        _session = started;
        return new LocalSandboxEndpoint(started.WorkerUrl, started.EnrollKey);
    }

    internal IConfinedProcessRunner ResolveConfinedProcessRunner()
        => confinedProcessRunner
            ?? services.GetService<IConfinedProcessRunner>()
            ?? ConfinedProcessRunners.ForCurrentPlatform(loggerFactory);

    private string[] ResolveConfiguredRoslynRoots()
    {
        var roslynOpts = services.GetService<IOptions<RoslynModuleOptions>>()?.Value;
        if (roslynOpts is null) { return []; }
        var roots = new List<string>();
        AddExistingDirs(roots, roslynOpts.AllowedRoots);
        AddExistingDirs(roots, roslynOpts.Repositories.Values);
        if (!string.IsNullOrWhiteSpace(roslynOpts.SolutionPath))
        {
            var slnDir = Directory.Exists(roslynOpts.SolutionPath)
                ? Path.GetFullPath(roslynOpts.SolutionPath)
                : Path.GetDirectoryName(Path.GetFullPath(roslynOpts.SolutionPath));
            if (!string.IsNullOrWhiteSpace(slnDir) && Directory.Exists(slnDir)) { roots.Add(slnDir); }
        }

        return [.. roots.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)];
    }

    private static void AddExistingDirs(List<string> roots, IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate)) { roots.Add(Path.GetFullPath(candidate)); }
        }
    }

    internal static ConfinementSpec BuildConfinementSpec(
        LocalSandboxLaunchCommand command, string assemblyPath, string contractsDirectory, string sessionWorkingDirectory,
        string enrollKey, string? kernelCallbackUrl = null, string? sandboxId = null, bool? isWindows = null, IReadOnlyList<string>? workspaceRoots = null)
        => SandboxBwrapLaunchBuilder.BuildConfinementSpec(command, assemblyPath, contractsDirectory, sessionWorkingDirectory, enrollKey, kernelCallbackUrl, sandboxId, isWindows, workspaceRoots);

    internal static LocalSandboxLaunchCommand ResolveLaunchCommand(string assemblyPath, string contractsDirectory, bool? isWindows = null)
        => SandboxBwrapLaunchBuilder.ResolveLaunchCommand(assemblyPath, contractsDirectory, isWindows);

    internal static string ResolveAssemblyPath(string? configuredPath)
        => SandboxShadowStager.ResolveAssemblyPath(configuredPath);

    internal static string NewOperationId() => Guid.NewGuid().ToString("N");

    internal static string StageShadowAssembly(string assemblyPath, string? shadowRoot = null)
        => SandboxShadowStager.StageShadowAssembly(assemblyPath, shadowRoot);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) { return; }
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_session is { } session) { _session = null; await session.DisposeAsync().ConfigureAwait(false); }
        }
        finally { _ = _lock.Release(); _lock.Dispose(); }
    }
}

internal sealed record LocalSandboxEndpoint(string WorkerUrl, string EnrollKey);

internal sealed record LocalSandboxLaunchCommand(string FileName, string[] Arguments);
