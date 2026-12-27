using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Tests.Support;

namespace IntoChat.Tests.E2E.Desktop;

[SupportedOSPlatform("windows")]
public sealed class WindowsDesktopShellHarness : IAsyncDisposable
{
    private static readonly SemaphoreSlim BuildGate = new(1, 1);
    private static readonly ConcurrentDictionary<int, string> FrameDumpPaths = new();
    private readonly List<Process> _windows = [];

    public static async Task<string> EnsureBuiltAsync(string repoRoot, CancellationToken ct = default)
    {
        var ui = Path.Combine(repoRoot, "ui");
        var exe = Path.Combine(ui, "build", "windows", "x64", "runner", "Release", "intochat_os_flutter.exe");
        var stamp = Path.Combine(ui, "build", "windows-e2e.stamp");

        await BuildGate.WaitAsync(ct);
        try
        {
            var hash = ComputeInputsHash(ui);
            if (File.Exists(exe) && File.Exists(stamp) && await File.ReadAllTextAsync(stamp, ct) == hash)
            {
                return exe;
            }

            using var build = Process.Start(new ProcessStartInfo("cmd.exe", "/d /c flutter build windows --release --no-pub")
            {
                WorkingDirectory = ui,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException("Failed to start flutter build windows.");

            var stdout = build.StandardOutput.ReadToEndAsync(ct);
            var stderr = build.StandardError.ReadToEndAsync(ct);
            await build.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromMinutes(10), ct);
            if (build.ExitCode != 0)
            {
                throw new InvalidOperationException($"flutter build windows failed ({build.ExitCode}):\n{await stderr}\n{await stdout}");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(stamp)!);
            await File.WriteAllTextAsync(stamp, hash, ct);
            return exe;
        }
        finally
        {
            BuildGate.Release();
        }
    }

    public Process StartWindow(
        string executablePath,
        KernelProcessHarness kernel,
        string? windowApp = null,
        string? windowKind = null,
        string? windowTitle = null,
        nint parentHwnd = 0)
    {
        var psi = new ProcessStartInfo(executablePath)
        {
            WorkingDirectory = Path.GetDirectoryName(executablePath)!,
            UseShellExecute = false,
        };
        psi.Environment["INTOCHATOS_UI_BASE"] = kernel.BaseAddress.ToString().TrimEnd('/');
        psi.Environment["INTOCHAT_PRESENCE_TOKEN"] = kernel.PresenceToken;
        psi.Environment["INTOCHATOS_SHELL"] = "host-native";
        psi.Environment["INTOCHATOS_CHAT"] = "main";
        psi.ArgumentList.Add($"--presence-token={kernel.PresenceToken}");
        psi.ArgumentList.Add("--shell-mode=host-native");
        if (!string.IsNullOrWhiteSpace(windowApp))
        {
            psi.ArgumentList.Add($"--into-window-app={windowApp}");
        }

        if (!string.IsNullOrWhiteSpace(windowKind))
        {
            psi.ArgumentList.Add($"--into-window-kind={windowKind}");
        }

        if (!string.IsNullOrWhiteSpace(windowTitle))
        {
            psi.ArgumentList.Add($"--into-window-title={windowTitle}");
        }

        if (parentHwnd != 0)
        {
            psi.ArgumentList.Add($"--into-parent-hwnd={parentHwnd}");
        }

        string? dumpPath = null;
        if (!string.Equals(windowKind, "secure", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(windowKind, "orb", StringComparison.OrdinalIgnoreCase))
        {
            dumpPath = Path.Combine(Path.GetTempPath(), $"intochat-win32-frame-{Guid.NewGuid():N}.rgba");
            psi.ArgumentList.Add($"--into-frame-dump={dumpPath}");
        }

        var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to launch '{executablePath}'.");
        if (dumpPath is not null)
        {
            FrameDumpPaths[proc.Id] = dumpPath;
        }
        _windows.Add(proc);
        return proc;
    }

    public static async Task<(int Width, int Height, int DistinctColors)> CaptureSettledScreenshotAsync(
        Process windowProcess,
        string outputPngPath,
        TimeSpan timeout,
        CancellationToken ct = default)
    {
        var deadline = TimeProvider.System.GetUtcNow() + timeout;
        Exception? lastError = null;
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (windowProcess.HasExited)
            {
                throw new InvalidOperationException($"Windows desktop shell exited prematurely with code {windowProcess.ExitCode}.");
            }

            var hwnd = Win32WindowCapture.FindMainWindowForProcess(windowProcess.Id);
            if (hwnd != 0)
            {
                try
                {
                    _ = FrameDumpPaths.TryGetValue(windowProcess.Id, out var dumpPath);
                    var result = Win32WindowCapture.CaptureToPng(hwnd, outputPngPath, dumpPath);
                    if (result.DistinctColors > 8)
                    {
                        return result;
                    }
                }
                catch (InvalidOperationException ex)
                {
                    lastError = ex;
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(400), ct);
        }

        throw new TimeoutException($"Timed out waiting for settled Windows desktop frame for PID {windowProcess.Id}.", lastError);
    }

    public ValueTask DisposeAsync()
    {
        foreach (var proc in _windows)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    _ = proc.WaitForExit(3000);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                _ = ex;
            }
            finally
            {
                if (FrameDumpPaths.TryRemove(proc.Id, out var dump))
                {
                    try { if (File.Exists(dump)) { File.Delete(dump); } }
                    catch (IOException) { }
                }
                proc.Dispose();
            }
        }

        _windows.Clear();
        return ValueTask.CompletedTask;
    }

    private static string ComputeInputsHash(string ui)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        IEnumerable<string> files =
        [
            .. Directory.EnumerateFiles(Path.Combine(ui, "lib"), "*", SearchOption.AllDirectories),
            .. Directory.EnumerateFiles(Path.Combine(ui, "windows", "runner"), "*", SearchOption.AllDirectories),
            .. new[] { "pubspec.yaml", "pubspec.lock" }.Select(name => Path.Combine(ui, name)).Where(File.Exists),
        ];
        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            sha.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(ui, file).Replace('\\', '/')));
            sha.AppendData(File.ReadAllBytes(file));
        }

        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
