using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;

namespace IntoChat.OS.Supervisor;

public static partial class PlatformIntegration
{
    private const int AttachParentProcess = -1;
    private const string ProtocolSubKey = @"Software\Classes\intochat";

    private static readonly string[] ManagedProcessNames =
    [
        "IntoChat.OS",
        "IntoChat",
        "intochat_os_flutter",
        "IntoChat.Kernel",
        "IntoChat.Sandbox",
    ];

    public static void AttachParentConsoleIfCli(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length == 0)
        {
            return;
        }

        foreach (var arg in args)
        {
            if (arg.StartsWith('-')
                && !string.Equals(arg, "--launch", StringComparison.OrdinalIgnoreCase))
            {
                _ = AttachConsole(AttachParentProcess);
                return;
            }
        }
    }

    public static FileStream? TryAcquireSingleInstanceLock(string homeDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(homeDir);
        var runDir = Path.Combine(homeDir, "run");
        Directory.CreateDirectory(runDir);
        var lockPath = Path.Combine(runDir, "supervisor.lock");
        try
        {
            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            stream.SetLength(0);
            var pidBytes = Encoding.UTF8.GetBytes($"{Environment.ProcessId}\n");
            stream.Write(pidBytes);
            stream.Flush();
            return stream;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static string ResolveInstallRoot(string baseDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDir);
        var full = Path.GetFullPath(baseDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var leaf = Path.GetFileName(full);
        if (string.Equals(leaf, "current", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrWhiteSpace(parent) && !IsFilesystemRoot(parent))
            {
                return parent;
            }
        }

        return full;
    }

    public static void StopProcessesUnderInstallRoot(string baseDir)
    {
        if (string.IsNullOrWhiteSpace(baseDir))
        {
            return;
        }

        var installRoot = ResolveInstallRoot(baseDir);
        if (string.IsNullOrWhiteSpace(installRoot) || IsFilesystemRoot(installRoot))
        {
            return;
        }

        var prefix = installRoot.EndsWith(Path.DirectorySeparatorChar)
            ? installRoot
            : installRoot + Path.DirectorySeparatorChar;
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var currentPid = Environment.ProcessId;

        foreach (var procName in ManagedProcessNames)
        {
            Process[] processes;
            try
            {
                processes = Process.GetProcessesByName(procName);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                continue;
            }

            foreach (var proc in processes)
            {
                using (proc)
                {
                    if (proc.Id == currentPid)
                    {
                        continue;
                    }

                    string? exePath;
                    try
                    {
                        exePath = proc.MainModule?.FileName;
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(exePath) || !exePath.StartsWith(prefix, comparison))
                    {
                        continue;
                    }

                    try
                    {
                        if (OperatingSystem.IsWindows())
                        {
                            _ = proc.CloseMainWindow();
                            if (proc.WaitForExit(1500))
                            {
                                continue;
                            }
                        }
                        else
                        {
                            TrySendSigTerm(proc.Id);
                            if (proc.WaitForExit(2000))
                            {
                                continue;
                            }
                        }

                        if (!proc.HasExited)
                        {
                            proc.Kill(entireProcessTree: true);
                            _ = proc.WaitForExit(5000);
                        }
                    }
                    catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                    {
                    }
                }
            }
        }
    }

    public static void RegisterProtocolHandler(string baseDir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(baseDir))
        {
            return;
        }

        var exePath = Path.Combine(Path.GetFullPath(baseDir), "IntoChat.OS.exe");
        if (!File.Exists(exePath))
        {
            return;
        }

        try
        {
            RegisterWindowsProtocolHandler(exePath);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    public static void UnregisterProtocolHandler(string baseDir)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(baseDir))
        {
            return;
        }

        try
        {
            UnregisterWindowsProtocolHandler(ResolveInstallRoot(baseDir));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RegisterWindowsProtocolHandler(string exePath)
    {
        using var root = Registry.CurrentUser.CreateSubKey(ProtocolSubKey);
        if (root is null)
        {
            return;
        }

        root.SetValue(null, "URL:IntoChat OS Protocol");
        root.SetValue("URL Protocol", string.Empty);

        using var iconKey = root.CreateSubKey("DefaultIcon");
        iconKey?.SetValue(null, $"\"{exePath}\",0");

        using var commandKey = root.CreateSubKey(@"shell\open\command");
        commandKey?.SetValue(null, $"\"{exePath}\" \"%1\"");
    }

    [SupportedOSPlatform("windows")]
    private static void UnregisterWindowsProtocolHandler(string installRoot)
    {
        if (string.IsNullOrWhiteSpace(installRoot) || IsFilesystemRoot(installRoot))
        {
            return;
        }

        using var commandKey = Registry.CurrentUser.OpenSubKey($@"{ProtocolSubKey}\shell\open\command");
        var cmd = commandKey?.GetValue(null) as string;
        if (!string.IsNullOrWhiteSpace(cmd)
            && !cmd.Contains(installRoot, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Registry.CurrentUser.DeleteSubKeyTree(ProtocolSubKey, throwOnMissingSubKey: false);
    }

    private static void TrySendSigTerm(int pid)
    {
        try
        {
            using var killer = Process.Start(new ProcessStartInfo("kill", $"-TERM {pid}")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
            _ = killer?.WaitForExit(1000);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
        }
    }

    private static bool IsFilesystemRoot(string path)
    {
        var root = Path.GetPathRoot(path)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalized = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(root, normalized, StringComparison.OrdinalIgnoreCase);
    }

    [SupportedOSPlatform("windows")]
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(int dwProcessId);
}
