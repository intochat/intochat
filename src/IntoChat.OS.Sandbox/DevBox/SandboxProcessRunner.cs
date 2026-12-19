using System.Diagnostics;
using System.Text;
using IntoChat.OS.Boot.Contracts;

namespace IntoChat.OS.Sandbox.DevBox;

internal sealed record SandboxProcessRequest(
    string FileName,
    IReadOnlyList<string>? Arguments = null,
    string? WorkingDirectory = null,
    IReadOnlyDictionary<string, string>? Environment = null,
    TimeSpan? Timeout = null,
    Action<int>? OnStarted = null,
    Action<string>? OnOutputLine = null,
    Action<string>? OnErrorLine = null,
    bool KeepOutput = true);

internal sealed record SandboxProcessResult(int ExitCode, string Output, string Error)
{
    public string Detail => string.IsNullOrWhiteSpace(Error) ? Output.Trim() : Error.Trim();
}

internal static class SandboxProcessRunner
{
    private static readonly TimeSpan DrainAfterKill = TimeSpan.FromSeconds(2);

    public static async Task<SandboxProcessResult> RunAsync(SandboxProcessRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var process = new Process { StartInfo = CreateStartInfo(request) };
        if (!process.Start())
        {
            throw new InvalidOperationException($"'{request.FileName}' did not start.");
        }

        request.OnStarted?.Invoke(process.Id);
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var outTask = DrainAsync(process.StandardOutput, request.KeepOutput ? stdout : null, request.OnOutputLine);
        var errTask = DrainAsync(process.StandardError, request.KeepOutput ? stderr : null, request.OnErrorLine);
        await WaitForExitOrKillAsync(process, request.Timeout, ct).ConfigureAwait(false);
        await AwaitDrainsAsync(outTask, errTask).ConfigureAwait(false);
        return new SandboxProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString());
    }

    private static ProcessStartInfo CreateStartInfo(SandboxProcessRequest request)
    {
        var psi = new ProcessStartInfo(request.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = request.WorkingDirectory ?? string.Empty,
        };
        foreach (var arg in request.Arguments ?? [])
        {
            psi.ArgumentList.Add(arg);
        }

        ChildEnvironmentPolicy.Scrub(psi);
        if (request.Environment is not null)
        {
            foreach (var (key, value) in request.Environment)
            {
                psi.Environment[key] = value;
            }
        }

        return psi;
    }

    private static async Task DrainAsync(StreamReader reader, StringBuilder? buffer, Action<string>? onLine)
    {
        while (await reader.ReadLineAsync(CancellationToken.None).ConfigureAwait(false) is { } line)
        {
            buffer?.AppendLine(line);
            onLine?.Invoke(line);
        }
    }

    private static async Task WaitForExitOrKillAsync(Process process, TimeSpan? timeout, CancellationToken ct)
    {
        try
        {
            if (timeout is { } limit)
            {
                await process.WaitForExitAsync(ct).WaitAsync(limit, ct).ConfigureAwait(false);
            }
            else
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
        }
        catch
        {
            TryKillTree(process);
            throw;
        }
    }

    private static async Task AwaitDrainsAsync(Task outTask, Task errTask)
    {
        try
        {
            await Task.WhenAll(outTask, errTask).WaitAsync(DrainAfterKill).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            System.Diagnostics.Debug.WriteLine("Timed out waiting for child process streams to drain.");
        }
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            System.Diagnostics.Debug.WriteLine($"Child process tree kill skipped: {ex.Message}");
        }
    }
}
