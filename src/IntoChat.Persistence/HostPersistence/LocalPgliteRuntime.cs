using System.Diagnostics;
using System.Globalization;
using IntoChat.Host.Strategies;
using Microsoft.Extensions.Configuration;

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

public sealed class LocalPgliteRuntime : IAsyncDisposable
{
    private readonly Process? _process;
    private readonly string? _unixSocketPath;

    private LocalPgliteRuntime(string connectionString, bool isEmbeddedPglite, Process? process, string? unixSocketPath)
    {
        ConnectionString = connectionString;
        IsEmbeddedPglite = isEmbeddedPglite;
        _process = process;
        _unixSocketPath = unixSocketPath;
    }

    public string ConnectionString { get; }

    public bool IsEmbeddedPglite { get; }

    public static async Task<LocalPgliteRuntime> StartAsync(
        SovereignHome home,
        IConfiguration? configuration = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(home);
        var external = ResolveExternalPostgres(configuration);
        if (!string.IsNullOrWhiteSpace(external))
        {
            return new LocalPgliteRuntime(external, isEmbeddedPglite: false, process: null, unixSocketPath: null);
        }

        var (fileName, baseArgs) = ResolveLauncher(configuration);
        var (args, unixSocketPath) = BuildArguments(baseArgs, home);
        var process = StartProcess(fileName, args);
        var readyLine = await WaitForReadyLineAsync(process, ct).ConfigureAwait(false);
        var connStr = ParseReadyConnectionString(readyLine, unixSocketPath);
        return new LocalPgliteRuntime(connStr, isEmbeddedPglite: true, process, unixSocketPath);
    }

    public async ValueTask DisposeAsync()
    {
        if (_process is not null)
        {
            await StopProcessAsync(_process).ConfigureAwait(false);
            _process.Dispose();
        }

        if (!string.IsNullOrWhiteSpace(_unixSocketPath) && File.Exists(_unixSocketPath))
        {
            try
            {
                File.Delete(_unixSocketPath);
            }
            catch (IOException ex)
            {
                Trace.TraceWarning("PGlite socket cleanup skipped: {0}", ex.Message);
            }
        }
    }

    private static string? ResolveExternalPostgres(IConfiguration? configuration)
        => configuration?.GetConnectionString("intochat-postgres")
            ?? configuration?.GetConnectionString("postgres")
            ?? configuration?["IntoChatOS:Storage:PostgresConnectionString"];

    private static (string FileName, List<string> BaseArgs) ResolveLauncher(IConfiguration? configuration)
    {
        var configuredBin = configuration?["INTOCHAT_PGLITE_BIN"] ?? Environment.GetEnvironmentVariable("INTOCHAT_PGLITE_BIN");
        if (!string.IsNullOrWhiteSpace(configuredBin))
        {
            return (configuredBin.Trim(), []);
        }

        var scriptPath = FindServerScriptPath();
        return ("node", [scriptPath]);
    }

    private static string FindServerScriptPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "software", "electric-sql", "pglite", "server.mjs"),
            Path.Combine(System.IO.Directory.GetCurrentDirectory(), "software", "electric-sql", "pglite", "server.mjs"),
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var probe = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && probe is not null; i++, probe = probe.Parent)
        {
            var path = Path.Combine(probe.FullName, "software", "electric-sql", "pglite", "server.mjs");
            if (File.Exists(path))
            {
                return path;
            }
        }

        return Path.Combine(System.IO.Directory.GetCurrentDirectory(), "software", "electric-sql", "pglite", "server.mjs");
    }

    private static (List<string> Args, string? UnixSocketPath) BuildArguments(List<string> baseArgs, SovereignHome home)
    {
        var args = new List<string>(baseArgs);
        if (home.IsInMemory)
        {
            args.AddRange(["--data-dir", "memory://", "--relaxed-durability"]);
        }
        else
        {
            var pgDir = Path.Combine(home.RootPath, "pglite");
            _ = System.IO.Directory.CreateDirectory(pgDir);
            args.AddRange(["--data-dir", pgDir]);
        }

        if (!OperatingSystem.IsWindows())
        {
            var runDir = home.IsInMemory ? Path.Combine(Path.GetTempPath(), $"intochat-pg-{Guid.NewGuid():N}") : Path.Combine(home.RootPath, "run");
            _ = System.IO.Directory.CreateDirectory(runDir);
            var socketPath = Path.Combine(runDir, ".s.PGSQL.5432");
            args.AddRange(["--unix-socket", socketPath]);
            return (args, socketPath);
        }

        args.AddRange(["--host", "127.0.0.1", "--port", "0"]);
        return (args, null);
    }

    private static Process StartProcess(string fileName, List<string> args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        var process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start PGlite runtime '{fileName}'.");
        return process;
    }

    private static async Task<string> WaitForReadyLineAsync(Process process, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            var line = await process.StandardOutput.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            if (line is null)
            {
                var err = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
                throw new InvalidOperationException($"PGlite runtime exited before ready: {err}");
            }

            if (line.StartsWith("INTOCHAT_PGLITE_READY", StringComparison.Ordinal))
            {
                return line;
            }
        }
    }

    private static string ParseReadyConnectionString(string readyLine, string? unixSocketPath)
    {
        if (!string.IsNullOrWhiteSpace(unixSocketPath))
        {
            var dir = Path.GetDirectoryName(unixSocketPath) ?? ".";
            return $"Host={dir};Port=5432;Username=postgres;Password=postgres;Database=postgres;SSL Mode=Disable;Pooling=false";
        }

        var host = "127.0.0.1";
        var port = 5432;
        foreach (var token in readyLine.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.StartsWith("host=", StringComparison.Ordinal)) { host = token[5..]; }
            else if (token.StartsWith("port=", StringComparison.Ordinal) && int.TryParse(token[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) { port = parsed; }
        }

        return $"Host={host};Port={port};Username=postgres;Password=postgres;Database=postgres;SSL Mode=Disable;Pooling=false";
    }

    private static async Task StopProcessAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.StandardInput.Close();
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
        catch (InvalidOperationException ex)
        {
            Trace.TraceWarning("PGlite stop skipped: {0}", ex.Message);
        }
    }
}
