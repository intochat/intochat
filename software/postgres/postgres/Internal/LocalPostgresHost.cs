using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using IntoChat.Telemetry;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Postgres.Software.Postgres.Contracts;

namespace Postgres.Software.Postgres.Internal;

/// <summary>
/// Manages an optional local Postgres-wire sidecar (<c>pgrust</c> on macOS/Linux/Docker or
/// managed <c>PostgreSQL 18</c> on Windows) without modifying upstream binaries.
/// </summary>
internal sealed class LocalPostgresHost(
    IOptions<PostgresModuleOptions> options,
    ILogger<LocalPostgresHost> logger,
    TimeProvider clock) : IHostedService, IAsyncDisposable
{
    private Process? _process;

    public string ActiveEngine => string.IsNullOrWhiteSpace(options.Value.Engine)
        ? PostgresModuleOptions.DefaultEngineForCurrentOs()
        : options.Value.Engine.Trim().ToLowerInvariant();

    public string ActiveConnectionString { get; private set; } = string.Empty;

    public bool IsRunning => _process is { HasExited: false };

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var cfg = options.Value;
        if (!string.IsNullOrWhiteSpace(cfg.ConnectionString))
        {
            ActiveConnectionString = cfg.ConnectionString;
            return;
        }

        if (!cfg.AutoStartLocalSidecar)
        {
            return;
        }

        var binaryPath = ResolveBinaryPath(cfg, ActiveEngine);
        if (binaryPath is null)
        {
            logger.LogInformation(
                "Local Postgres sidecar '{Engine}' binary not found in '{BinaryDirectory}'; skipping local sidecar startup.",
                ActiveEngine,
                cfg.BinaryDirectory ?? "(default)");
            return;
        }

        var dataDir = string.IsNullOrWhiteSpace(cfg.DataDirectory)
            ? ResolveDefaultDataDirectory(ActiveEngine)
            : cfg.DataDirectory;
        Directory.CreateDirectory(dataDir);

        if (NeedsInitDb(ActiveEngine, dataDir))
        {
            var initDbPath = ResolveInitDbPath(binaryPath);
            if (initDbPath is null)
            {
                logger.LogWarning(
                    "Local Postgres sidecar '{Engine}' data directory '{DataDir}' is uninitialized and 'initdb' was not found alongside '{BinaryPath}'.",
                    ActiveEngine,
                    dataDir,
                    binaryPath);
                return;
            }

            await RunInitDbAsync(initDbPath, dataDir, cancellationToken);
            IntoChatTelemetry.StorageInitDbRuns.Add(1, new KeyValuePair<string, object?>("engine", ActiveEngine));
        }

        var bootStartedAt = clock.GetTimestamp();
        var port = cfg.LocalPort > 0 ? cfg.LocalPort : IntoChat.Sdk.Orleans.LoopbackOrleansPorts.AllocateFreeLoopbackPort();
        var psi = new ProcessStartInfo
        {
            FileName = binaryPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        psi.ArgumentList.Add("-D");
        psi.ArgumentList.Add(dataDir);
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(port.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("listen_addresses=127.0.0.1");
        if (!OperatingSystem.IsWindows())
        {
            psi.ArgumentList.Add("-k");
            psi.ArgumentList.Add(dataDir);
        }

        _process = Process.Start(psi);
        if (_process is null)
        {
            logger.LogWarning("Failed to launch local Postgres sidecar '{Engine}' at '{Path}'.", ActiveEngine, binaryPath);
            return;
        }

        await WaitForPortReadyAsync(port, TimeSpan.FromSeconds(10), cancellationToken);
        IntoChatTelemetry.StorageSidecarBootMs.Record(
            clock.GetElapsedTime(bootStartedAt).TotalMilliseconds,
            new KeyValuePair<string, object?>("engine", ActiveEngine));
        var dbName = string.IsNullOrWhiteSpace(cfg.DatabaseName) ? "intochat" : cfg.DatabaseName;
        ActiveConnectionString = $"Host=127.0.0.1;Port={port};Database={dbName};Username=postgres;Password=postgres";
        logger.LogInformation("Local Postgres sidecar '{Engine}' started on 127.0.0.1:{Port}.", ActiveEngine, port);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        StopProcess();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        StopProcess();
        return ValueTask.CompletedTask;
    }

    internal static string ResolvePersistentDataRoot()
    {
        var envHome = Environment.GetEnvironmentVariable("INTOCHAT_HOME");
        if (!string.IsNullOrWhiteSpace(envHome))
        {
            return Path.GetFullPath(envHome.Trim());
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData, "IntoChat.OS");
        }

        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(userProfile, ".intochat-os");
    }

    internal static string ResolveDefaultDataDirectory(string engine)
    {
        var normalizedEngine = string.IsNullOrWhiteSpace(engine)
            ? PostgresModuleOptions.DefaultEngineForCurrentOs()
            : engine.Trim().ToLowerInvariant();
        return Path.Combine(ResolvePersistentDataRoot(), "pgdata", normalizedEngine);
    }

    internal static bool NeedsInitDb(string engine, string dataDir)
    {
        _ = engine;
        return !File.Exists(Path.Combine(dataDir, "PG_VERSION"));
    }

    internal static string[] BuildInitDbArguments(string dataDir)
        => ["-D", dataDir, "-U", "postgres", "--auth=trust", "--encoding=UTF8"];

    internal static string? ResolveInitDbPath(string postgresBinaryPath)
    {
        var dir = Path.GetDirectoryName(postgresBinaryPath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }

        var initDbName = OperatingSystem.IsWindows() ? "initdb.exe" : "initdb";
        var candidate = Path.Combine(dir, initDbName);
        return File.Exists(candidate) ? candidate : null;
    }

    internal static string? ResolveBinaryPath(PostgresModuleOptions cfg, string engine)
    {
        if (string.IsNullOrWhiteSpace(cfg.BinaryDirectory) || !Directory.Exists(cfg.BinaryDirectory))
        {
            return null;
        }

        string[] candidateNames = string.Equals(engine, PostgresModuleOptions.EnginePgRust, StringComparison.OrdinalIgnoreCase)
            ? (OperatingSystem.IsWindows() ? ["postgres.exe", "pgrust.exe"] : ["postgres", "pgrust"])
            : (OperatingSystem.IsWindows() ? ["postgres.exe"] : ["postgres"]);

        string[] searchDirs = [cfg.BinaryDirectory, Path.Combine(cfg.BinaryDirectory, "bin")];
        foreach (var dir in searchDirs)
        {
            foreach (var exeName in candidateNames)
            {
                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private async Task RunInitDbAsync(string initDbPath, string dataDir, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = initDbPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in BuildInitDbArguments(dataDir))
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start initdb at '{initDbPath}'.");
        await proc.WaitForExitAsync(cancellationToken);
        if (proc.ExitCode != 0)
        {
            var stderr = await proc.StandardError.ReadToEndAsync(cancellationToken);
            throw new InvalidOperationException(
                $"initdb exited with code {proc.ExitCode} for '{dataDir}': {stderr.Trim()}");
        }

        logger.LogInformation("Initialized local PostgreSQL cluster at '{DataDir}' via '{InitDbPath}'.", dataDir, initDbPath);
    }

    private async Task WaitForPortReadyAsync(int port, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = clock.GetUtcNow() + timeout;
        while (clock.GetUtcNow() < deadline && !cancellationToken.IsCancellationRequested)
        {
            if (_process is { HasExited: true })
            {
                return;
            }

            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync("127.0.0.1", port, cancellationToken);
                return;
            }
            catch (SocketException)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), clock, cancellationToken);
            }
        }
    }

    private void StopProcess()
    {
        var proc = Interlocked.Exchange(ref _process, null);
        if (proc is null)
        {
            return;
        }

        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        finally
        {
            proc.Dispose();
        }
    }
}
