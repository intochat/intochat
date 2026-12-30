using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Npgsql;

namespace IntoChat.Tests.Support;

public static class DockerTestHelper
{
    public static async Task RunDockerAsync(string args, CancellationToken ct = default)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "docker",
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("Failed to start docker CLI.");

        var stderr = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"docker {args} failed ({proc.ExitCode}): {stderr}");
        }
    }

    public static async Task TryStopContainerAsync(string name)
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo
            {
                FileName = "docker",
                Arguments = $"rm -f {name}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            });
            if (proc is not null)
            {
                await proc.WaitForExitAsync().ConfigureAwait(false);
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Best-effort cleanup.
        }
        catch (InvalidOperationException)
        {
            // Best-effort cleanup.
        }
    }

    public static async Task WaitForPostgresReadyAsync(
        string connectionString,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(45);
        var started = Stopwatch.GetTimestamp();
        Exception? lastError = null;
        while (Stopwatch.GetElapsedTime(started) < effectiveTimeout)
        {
            try
            {
                await using var conn = new NpgsqlConnection(connectionString);
                await conn.OpenAsync(ct).ConfigureAwait(false);
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT 1";
                _ = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (ex is NpgsqlException or SocketException or IOException)
            {
                lastError = ex;
                await Task.Delay(500, ct).ConfigureAwait(false);
            }
        }

        throw new TimeoutException($"PostgreSQL container did not become ready within {effectiveTimeout}: {lastError?.Message}", lastError);
    }

    public static async Task WaitForHttpReadyAsync(
        string url,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(60);
        var started = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(started) < effectiveTimeout)
        {
            try
            {
                using var resp = await http.GetAsync(url, ct).ConfigureAwait(false);
                if (resp.StatusCode == HttpStatusCode.OK)
                {
                    return;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Keep waiting for container HTTP startup.
            }

            await Task.Delay(1000, ct).ConfigureAwait(false);
        }

        throw new TimeoutException($"HTTP endpoint '{url}' did not return 200 OK within {effectiveTimeout}.");
    }
}
