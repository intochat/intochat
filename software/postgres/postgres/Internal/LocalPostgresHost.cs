using System.Diagnostics;
using System.Net.Sockets;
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
            ? Path.Combine(Path.GetTempPath(), "intochat-postgres", ActiveEngine)
            : cfg.DataDirectory;
        Directory.CreateDirectory(dataDir);

        var port = cfg.LocalPort > 0 ? cfg.LocalPort : 54329;
        var psi = new ProcessStartInfo
        {
            FileName = binaryPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        if (string.Equals(ActiveEngine, PostgresModuleOptions.EnginePgRust, StringComparison.OrdinalIgnoreCase))
        {
            psi.ArgumentList.Add("--port");
            psi.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            psi.ArgumentList.Add("--data-dir");
            psi.ArgumentList.Add(dataDir);
        }
        else
        {
            psi.ArgumentList.Add("-D");
            psi.ArgumentList.Add(dataDir);
            psi.ArgumentList.Add("-p");
            psi.ArgumentList.Add(port.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        _process = Process.Start(psi);
        if (_process is null)
        {
            logger.LogWarning("Failed to launch local Postgres sidecar '{Engine}' at '{Path}'.", ActiveEngine, binaryPath);
            return;
        }

        await WaitForPortReadyAsync(port, TimeSpan.FromSeconds(10), cancellationToken);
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

    internal static string? ResolveBinaryPath(PostgresModuleOptions cfg, string engine)
    {
        if (string.IsNullOrWhiteSpace(cfg.BinaryDirectory) || !Directory.Exists(cfg.BinaryDirectory))
        {
            return null;
        }

        var exeName = string.Equals(engine, PostgresModuleOptions.EnginePgRust, StringComparison.OrdinalIgnoreCase)
            ? (OperatingSystem.IsWindows() ? "pgrust.exe" : "pgrust")
            : (OperatingSystem.IsWindows() ? "postgres.exe" : "postgres");

        var candidate = Path.Combine(cfg.BinaryDirectory, exeName);
        return File.Exists(candidate) ? candidate : null;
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
