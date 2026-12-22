using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Webhooks;

public static partial class CloudflaredPidFile
{
    public const string FileName = "cloudflared.pid";

    public static string In(string folder) => Path.Combine(folder, FileName);

    public static void Record(string file, int processId, DateTime startedAt)
    {
        System.IO.Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, string.Create(CultureInfo.InvariantCulture, $"{processId}\n{startedAt.ToUniversalTime().Ticks}"));
    }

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
            WarnRemovingPidRecord(log, error);
            return false;
        }
    }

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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove the cloudflared pid record.")]
    private static partial void WarnRemovingPidRecord(ILogger logger, Exception exception);
}
