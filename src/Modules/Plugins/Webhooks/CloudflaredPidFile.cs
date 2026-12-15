using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Webhooks;

// The cloudflared this kernel started, recorded by process id and start time beside the binary. A kernel that dies hard (where
// no kill-with-parent job holds the child) can leave cloudflared tunnelling to a loopback port something else may take next;
// the next start reads this record and kills that survivor before it opens a tunnel of its own. Id and start time together name
// one process, so a reused id is never mistaken for it.
public static partial class CloudflaredPidFile
{
    public const string FileName = "cloudflared.pid";

    public static string In(string folder) => Path.Combine(folder, FileName);

    public static void Record(string file, int processId, DateTime startedAt)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Create(CultureInfo.InvariantCulture, $"{processId}\n{startedAt.ToUniversalTime().Ticks}"));
    }

    // False when the record could not be removed; the next start still checks id and start time before it kills anything.
    public static bool Clear(string file, ILogger? logger = null)
    {
        var log = logger ?? NullLogger.Instance;
        try
        {
            File.Delete(file);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Warn_removing_the_cloudflared_pid_record(log, error);
            return false;
        }
    }

    // Kills the recorded process when it still runs with the recorded start time; answers whether it did. The record is cleared.
    public static bool KillStale(string file, ILogger? logger = null)
    {
        if (Read(file) is not { } record) { return false; }
        Clear(file, logger);
        Process process;
        try { process = Process.GetProcessById(record.ProcessId); }
        catch (ArgumentException) { return false; }

        using (process)
        {
            try
            {
                if (process.HasExited || Math.Abs((process.StartTime.ToUniversalTime() - record.StartedAt).TotalSeconds) > 1) { return false; }
                process.Kill(entireProcessTree: true);
                process.WaitForExit(TimeSpan.FromSeconds(5));
                return true;
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
            {
                return false;
            }
        }
    }

    private static (int ProcessId, DateTime StartedAt)? Read(string file)
    {
        try
        {
            if (!File.Exists(file)) { return null; }
            var lines = File.ReadAllLines(file);
            return lines.Length >= 2 && int.TryParse(lines[0], CultureInfo.InvariantCulture, out var id)
                && long.TryParse(lines[1], CultureInfo.InvariantCulture, out var ticks) && ticks > 0 && ticks <= DateTime.MaxValue.Ticks
                ? (id, new DateTime(ticks, DateTimeKind.Utc))
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "could not remove the cloudflared pid record")]
    private static partial void Warn_removing_the_cloudflared_pid_record(ILogger logger, Exception exception);
}
