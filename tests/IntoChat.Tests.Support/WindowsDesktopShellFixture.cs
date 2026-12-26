using System.Diagnostics;

namespace IntoChat.Tests.Support;

public sealed class WindowsDesktopShellFixture : IAsyncDisposable
{
    private Process? _process;

    public bool IsRunning => _process is { HasExited: false };

    public int? ProcessId => IsRunning ? _process?.Id : null;

    public Task<bool> TryStartAsync(string? executablePath = null, string? kernelUrl = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult(false);
        }

        var path = executablePath ?? ResolveDefaultExecutablePath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return Task.FromResult(false);
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = path,
            WorkingDirectory = Path.GetDirectoryName(path) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        if (!string.IsNullOrWhiteSpace(kernelUrl))
        {
            startInfo.Environment["INTOCHAT_KERNEL_URL"] = kernelUrl;
        }

        _process = Process.Start(startInfo);
        return Task.FromResult(IsRunning);
    }

    public ValueTask DisposeAsync()
    {
        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Process already exited.
            }
            finally
            {
                _process.Dispose();
                _process = null;
            }
        }

        return ValueTask.CompletedTask;
    }

    private static string? ResolveDefaultExecutablePath()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            var candidate = Path.Combine(
                current.FullName,
                "ui",
                "build",
                "windows",
                "x64",
                "runner",
                "Release",
                "intochat_os_flutter_shell.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        return null;
    }
}
