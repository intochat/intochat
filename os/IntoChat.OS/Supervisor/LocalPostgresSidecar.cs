using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace IntoChat.OS.Supervisor;

/// <summary>
/// Ring-0 supervisor sidecar that boots bundled <c>pgrust</c> (Linux/macOS) or portable
/// <c>PostgreSQL 18</c> (Windows) on an OS-assigned free loopback port before <c>IntoChat.Kernel</c>
/// starts, ensuring Orleans grain storage has a live Postgres-wire endpoint with zero hardcoded ports.
/// </summary>
internal sealed class LocalPostgresSidecar : IAsyncDisposable
{
    private Process? _process;

    private LocalPostgresSidecar(Process process, string connectionString, int port)
    {
        _process = process;
        ConnectionString = connectionString;
        Port = port;
    }

    public string ConnectionString { get; }

    public int Port { get; }

    public static async Task<LocalPostgresSidecar?> TryStartAsync(
        string baseDir,
        string homeDir,
        Action<string> log,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IntoChatOS__Software__postgres__postgres__ConnectionString")))
        {
            return null;
        }

        var postgresExe = ResolvePostgresExecutable(baseDir);
        if (postgresExe is null)
        {
            log("LocalPostgresSidecar: no bundled postgres/pgrust binary found; skipping sidecar.");
            return null;
        }

        var dataDir = Path.Combine(homeDir, "state", "pgdata");
        var runDir = Path.Combine(homeDir, "run");
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(runDir);

        if (!File.Exists(Path.Combine(dataDir, "PG_VERSION")))
        {
            var initDbExe = ResolveSiblingExecutable(postgresExe, OperatingSystem.IsWindows() ? "initdb.exe" : "initdb");
            if (initDbExe is null)
            {
                log($"LocalPostgresSidecar: PG_VERSION missing in '{dataDir}' and initdb not found alongside '{postgresExe}'.");
                return null;
            }

            log($"LocalPostgresSidecar: initializing cluster at '{dataDir}' via '{initDbExe}'.");
            await RunInitDbAsync(initDbExe, dataDir, log, ct).ConfigureAwait(false);
        }

        var port = AllocateFreeLoopbackPort();
        var psi = new ProcessStartInfo(postgresExe)
        {
            WorkingDirectory = Path.GetDirectoryName(postgresExe) ?? baseDir,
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
            psi.ArgumentList.Add(runDir);
        }

        var proc = Process.Start(psi);
        if (proc is null)
        {
            log($"LocalPostgresSidecar: failed to start '{postgresExe}'.");
            return null;
        }

        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
            {
                log($"[postgres] {e.Data}");
            }
        };
        proc.BeginErrorReadLine();

        var ready = await WaitForTcpReadyAsync(port, proc, TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
        if (!ready)
        {
            log($"LocalPostgresSidecar: postgres failed to become ready on 127.0.0.1:{port}.");
            TryKill(proc);
            proc.Dispose();
            return null;
        }

        var cs = $"Host=127.0.0.1;Port={port};Database=postgres;Username=postgres;Password=postgres";
        log($"LocalPostgresSidecar: ready on 127.0.0.1:{port}.");
        return new LocalPostgresSidecar(proc, cs, port);
    }

    public ValueTask DisposeAsync()
    {
        var proc = Interlocked.Exchange(ref _process, null);
        if (proc is not null)
        {
            TryKill(proc);
            proc.Dispose();
        }

        return ValueTask.CompletedTask;
    }

    private static string? ResolvePostgresExecutable(string baseDir)
    {
        var envOverride = Environment.GetEnvironmentVariable("INTOCHAT_POSTGRES_BIN");
        var exeName = OperatingSystem.IsWindows() ? "postgres.exe" : "postgres";
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            if (File.Exists(envOverride))
            {
                return envOverride;
            }

            var underEnv = Path.Combine(envOverride, exeName);
            if (File.Exists(underEnv))
            {
                return underEnv;
            }
        }

        string[] candidates =
        [
            Path.Combine(baseDir, "runtime", "postgres", "bin", exeName),
            Path.Combine(baseDir, "..", "Resources", "runtime", "postgres", "bin", exeName),
            Path.Combine(baseDir, "runtime", "bin", exeName),
            Path.Combine(baseDir, "..", "Resources", "runtime", "bin", exeName),
        ];

        return candidates.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    }

    private static string? ResolveSiblingExecutable(string postgresExe, string siblingName)
    {
        var dir = Path.GetDirectoryName(postgresExe);
        if (string.IsNullOrWhiteSpace(dir))
        {
            return null;
        }

        var candidate = Path.Combine(dir, siblingName);
        return File.Exists(candidate) ? candidate : null;
    }

    private static async Task RunInitDbAsync(string initDbExe, string dataDir, Action<string> log, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(initDbExe)
        {
            WorkingDirectory = Path.GetDirectoryName(initDbExe) ?? dataDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-D");
        psi.ArgumentList.Add(dataDir);
        psi.ArgumentList.Add("-U");
        psi.ArgumentList.Add("postgres");
        psi.ArgumentList.Add("--auth=trust");
        psi.ArgumentList.Add("--encoding=UTF8");
        psi.ArgumentList.Add("--no-instructions");

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to launch '{initDbExe}'.");
        var stderrTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            log($"LocalPostgresSidecar: initdb failed ({proc.ExitCode}): {stderr.Trim()}");
            throw new InvalidOperationException($"initdb failed with exit code {proc.ExitCode}: {stderr.Trim()}");
        }
    }

    private static int AllocateFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static async Task<bool> WaitForTcpReadyAsync(int port, Process proc, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = TimeProvider.System.GetUtcNow() + timeout;
        while (TimeProvider.System.GetUtcNow() < deadline && !ct.IsCancellationRequested)
        {
            if (proc.HasExited)
            {
                return false;
            }

            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
                return true;
            }
            catch (SocketException)
            {
                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }

        return false;
    }

    private static void TryKill(Process proc)
    {
        try
        {
            if (!proc.HasExited)
            {
                proc.Kill(entireProcessTree: true);
                _ = proc.WaitForExit(5000);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }
}
