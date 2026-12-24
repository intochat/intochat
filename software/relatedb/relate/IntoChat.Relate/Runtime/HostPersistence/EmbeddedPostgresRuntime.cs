using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using IntoChat.Host.Strategies;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace IntoChat.Host.Persistence;

public sealed class PostgresCommandGate : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async ValueTask<T> ExecuteAsync<T>(Func<CancellationToken, ValueTask<T>> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { return await action(ct).ConfigureAwait(false); }
        finally { _ = _gate.Release(); }
    }

    public async ValueTask ExecuteAsync(Func<CancellationToken, ValueTask> action, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { await action(ct).ConfigureAwait(false); }
        finally { _ = _gate.Release(); }
    }

    public void Dispose() => _gate.Dispose();
}

public sealed class EmbeddedPostgresRuntime : IAsyncDisposable
{
    private readonly Process? _process;
    private readonly string? _binDir;
    private readonly string? _dataDir;
    private readonly bool _deleteDataOnDispose;

    private EmbeddedPostgresRuntime(string connectionString, bool isEmbedded, Process? process, string? binDir, string? dataDir, bool deleteDataOnDispose)
    {
        ConnectionString = connectionString;
        IsEmbedded = isEmbedded;
        _process = process;
        _binDir = binDir;
        _dataDir = dataDir;
        _deleteDataOnDispose = deleteDataOnDispose;
    }

    public string ConnectionString { get; }

    public bool IsEmbedded { get; }

    public static async Task<EmbeddedPostgresRuntime> StartAsync(
        SovereignHome home,
        IConfiguration? configuration = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(home);
        var external = ResolveExternalPostgres(configuration);
        if (!string.IsNullOrWhiteSpace(external))
        {
            return new EmbeddedPostgresRuntime(external, false, null, null, null, false);
        }

        var binDir = await EmbeddedPostgresBinaries.EnsureBinariesAsync(configuration, ct).ConfigureAwait(false);
        var (dataDir, ephemeral) = PrepareDataDirectory(home);
        await EnsureClusterInitializedAsync(binDir, dataDir, ct).ConfigureAwait(false);
        CleanStalePostmasterPidIfDead(dataDir);

        var port = ReserveFreeLoopbackPort();
        var process = StartPostgresProcess(binDir, dataDir, home, port, ephemeral);
        var connStr = $"Host=127.0.0.1;Port={port};Username=postgres;Database=postgres;SSL Mode=Disable;Pooling=true;Maximum Pool Size=32";
        await WaitUntilReadyAsync(process, connStr, ct).ConfigureAwait(false);
        return new EmbeddedPostgresRuntime(connStr, true, process, binDir, dataDir, ephemeral);
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (_process is not null)
        {
            await StopPostgresAsync().ConfigureAwait(false);
            _process.Dispose();
        }

        if (_deleteDataOnDispose && !string.IsNullOrWhiteSpace(_dataDir) && System.IO.Directory.Exists(_dataDir))
        {
            try { System.IO.Directory.Delete(_dataDir, recursive: true); }
            catch (IOException ex) { Trace.TraceWarning("Ephemeral Postgres data cleanup skipped: {0}", ex.Message); }
        }
    }

    private static string? ResolveExternalPostgres(IConfiguration? configuration)
        => configuration?.GetConnectionString("intochat-postgres")
            ?? configuration?.GetConnectionString("postgres")
            ?? configuration?["IntoChatOS:Storage:PostgresConnectionString"];

    private static (string DataDir, bool Ephemeral) PrepareDataDirectory(SovereignHome home)
    {
        if (home.IsInMemory)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"ic-pg17-{Guid.NewGuid():N}");
            _ = System.IO.Directory.CreateDirectory(tempDir);
            return (tempDir, true);
        }

        var persistentDir = home.PostgresDataDir;
        _ = System.IO.Directory.CreateDirectory(persistentDir);
        return (persistentDir, false);
    }

    private static async Task EnsureClusterInitializedAsync(string binDir, string dataDir, CancellationToken ct)
    {
        if (File.Exists(Path.Combine(dataDir, "PG_VERSION"))) { return; }
        var initDbExe = Path.Combine(binDir, EmbeddedPostgresBinaries.ExecutableName("initdb"));
        var psi = CreateToolStartInfo(initDbExe, ["-D", dataDir, "-U", "postgres", "-A", "trust", "-E", "UTF8", "--no-locale"]);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start initdb.");
        var stdErr = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        var stdOut = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"initdb failed ({proc.ExitCode}): {stdErr} {stdOut}");
        }
    }

    private static void CleanStalePostmasterPidIfDead(string dataDir)
    {
        var pidFile = Path.Combine(dataDir, "postmaster.pid");
        if (!File.Exists(pidFile)) { return; }
        var firstLine = File.ReadLines(pidFile).FirstOrDefault();
        if (!int.TryParse(firstLine?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) { return; }
        try { _ = Process.GetProcessById(pid); }
        catch (ArgumentException) { File.Delete(pidFile); }
    }

    private static int ReserveFreeLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static Process StartPostgresProcess(string binDir, string dataDir, SovereignHome home, int port, bool ephemeral)
    {
        var pgExe = Path.Combine(binDir, EmbeddedPostgresBinaries.ExecutableName("postgres"));
        List<string> args = ["-D", dataDir, "-h", "127.0.0.1", "-p", port.ToString(CultureInfo.InvariantCulture)];
        if (ephemeral) { args.Add("-F"); }
        if (OperatingSystem.IsWindows()) { args.AddRange(["-k", string.Empty]); }
        else
        {
            var runDir = ephemeral ? dataDir : home.PostgresSocketDir;
            _ = System.IO.Directory.CreateDirectory(runDir);
            args.AddRange(["-k", runDir]);
        }

        var psi = CreateToolStartInfo(pgExe, args);
        return Process.Start(psi) ?? throw new InvalidOperationException("Failed to start embedded postgres server.");
    }

    private static async Task WaitUntilReadyAsync(Process process, string connStr, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (!timeout.IsCancellationRequested)
        {
            if (process.HasExited)
            {
                var err = await process.StandardError.ReadToEndAsync(CancellationToken.None).ConfigureAwait(false);
                throw new InvalidOperationException($"Embedded postgres exited during startup ({process.ExitCode}): {err}");
            }

            if (await TryPingPostgresAsync(connStr, timeout.Token).ConfigureAwait(false)) { return; }
            await Task.Delay(60, timeout.Token).ConfigureAwait(false);
        }

        throw new TimeoutException("Embedded PostgreSQL 17 did not become ready within 20 seconds.");
    }

    private static async Task<bool> TryPingPostgresAsync(string connStr, CancellationToken ct)
    {
        try
        {
            await using var conn = new NpgsqlConnection(connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand("SELECT 1;", conn);
            _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException or IOException)
        {
            return false;
        }
    }

    private async Task StopPostgresAsync()
    {
        if (_process is null || _process.HasExited) { return; }
        try
        {
            if (!string.IsNullOrWhiteSpace(_binDir) && !string.IsNullOrWhiteSpace(_dataDir))
            {
                var pgCtl = Path.Combine(_binDir, EmbeddedPostgresBinaries.ExecutableName("pg_ctl"));
                using var stopProc = Process.Start(CreateToolStartInfo(pgCtl, ["stop", "-D", _dataDir, "-m", "fast", "-w", "-t", "5"]));
                if (stopProc is not null) { await stopProc.WaitForExitAsync().ConfigureAwait(false); }
            }
            if (!_process.HasExited) { _process.Kill(entireProcessTree: true); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Trace.TraceWarning("Embedded Postgres stop warning: {0}", ex.Message);
        }
    }

    private static ProcessStartInfo CreateToolStartInfo(string fileName, IReadOnlyList<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["LC_ALL"] = "C";
        psi.Environment["LANG"] = "C";
        foreach (var arg in args) { psi.ArgumentList.Add(arg); }
        return psi;
    }
}
