using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Workspace.DevBox;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Workspace.Entities;

internal static partial class GitCliCommandRunner
{
    public static async Task<string?> TrySlotExecAsync(
        ICompartmentSlotPool? slotPool, string brainId, string[] cmd, ILogger logger, CancellationToken ct)
    {
        if (slotPool is null) { return null; }
        try
        {
            var holder = $"brain/{brainId}";
            var snapshot = await slotPool.GetPoolSnapshotAsync(ct: ct).ConfigureAwait(true);
            var active = snapshot.Slots.FirstOrDefault(s => s.Holder.StartsWith(holder, StringComparison.Ordinal) && s.State == CompartmentSlotState.Active);
            if (active is null) { return null; }
            var exec = await slotPool.ExecAsync(active.Holder, active.SlotId, cmd, ct: ct).ConfigureAwait(true);
            return exec.Ok ? exec.Stdout : null;
        }
        catch (Exception ex) when (ex is OrchestratorIpcException or SocketException or IOException or TimeoutException)
        {
            LogSlotProbeUnavailable(logger, ex);
            return null;
        }
    }

    public static async Task<string?> RunLocalGitAsync(string workingDirectory, string[] args, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("git")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in args) { psi.ArgumentList.Add(arg); }
            using var proc = Process.Start(psi);
            if (proc is null) { return null; }
            var stdout = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);
            return proc.ExitCode == 0 ? stdout : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public static string[] ParsePorcelainFiles(string output)
        => [.. output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(static line => line.Length > 3 ? line[3..].Trim() : line.Trim())
            .Where(static path => path.Length > 0)];

    public static string[] ExtractDiffFilePaths(string diff)
    {
        if (string.IsNullOrWhiteSpace(diff)) { return []; }
        var files = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in diff.Split('\n'))
        {
            if (line.StartsWith("+++ b/", StringComparison.Ordinal)) { files.Add(line["+++ b/".Length..].Trim()); }
        }
        return [.. files];
    }

    public static string? ExtractMcpText(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("isError", out var err) && err.ValueKind == JsonValueKind.True) { return null; }
        if (root.ValueKind == JsonValueKind.String) { return root.GetString(); }
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var item in content.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("text", out var txt) && txt.ValueKind == JsonValueKind.String)
                {
                    if (sb.Length > 0) { sb.Append('\n'); }
                    sb.Append(txt.GetString());
                }
            }
            if (sb.Length > 0) { return sb.ToString(); }
        }
        var raw = root.GetRawText();
        return string.IsNullOrWhiteSpace(raw) ? null : raw;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Compartment slot VCS probe unavailable; falling back.")]
    private static partial void LogSlotProbeUnavailable(ILogger logger, Exception error);
}
