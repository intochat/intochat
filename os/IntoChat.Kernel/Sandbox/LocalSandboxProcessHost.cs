using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Extensions.Options;

namespace IntoChat.Kernel.Sandbox;

internal sealed partial class LocalSandboxProcessHost(
    IOptions<SandboxOptions> options,
    IHttpClientFactory httpClientFactory,
    ILogger<LocalSandboxProcessHost> logger) : IAsyncDisposable
{
    internal const string EnrollKeyStdinArg = "--enroll-key-stdin";

    private readonly SemaphoreSlim _gate = new(1, 1);
    private Process? _process;
    private nint _windowsJobHandle;
    private string? _workerUrl;
    private string? _enrollKey;

    public async Task<(string WorkerUrl, string? EnrollKey)> EnsureWorkerAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(options.Value.Url))
        {
            return (options.Value.Url.Trim().TrimEnd('/'), options.Value.EnrollKey);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } && _workerUrl is not null)
            {
                return (_workerUrl, _enrollKey);
            }

            var sandboxDll = ResolveSandboxAssemblyPath()
                ?? throw new InvalidOperationException("IntoChat.OS.Sandbox.dll not found and IntoChatOS:Sandbox:Url is not configured.");
            var port = AllocateFreePort();
            var url = $"http://127.0.0.1:{port}";
            var key = Convert.ToHexStringLower(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));

            var psi = BuildWorkerStartInfo(sandboxDll, url, options.Value, logger: logger);
            var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start IntoChat.OS.Sandbox process.");

            nint jobHandle = 0;
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    jobHandle = TryAttachWindowsRestrictedJobObject(proc, options.Value.RequireOsIsolation, logger);
                }

                // Deliver enrollment key over private startup stdin channel (never in child environment variables).
                await proc.StandardInput.WriteLineAsync(key).ConfigureAwait(false);
                await proc.StandardInput.FlushAsync(ct).ConfigureAwait(false);
                proc.StandardInput.Close();

                var stderr = new StringBuilder();
                proc.OutputDataReceived += static (_, _) => { };
                proc.ErrorDataReceived += (_, e) =>
                {
                    if (e.Data is not null)
                    {
                        lock (stderr) { stderr.AppendLine(e.Data); }
                    }
                };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                await WaitForReadyAsync(proc, url, stderr, httpClientFactory, ct).ConfigureAwait(false);
            }
            catch
            {
                try { if (!proc.HasExited) { proc.Kill(entireProcessTree: true); } } catch { /* best-effort teardown */ }
                proc.Dispose();
                CloseWindowsJobHandle(ref jobHandle);
                throw;
            }

            _process = proc;
            _windowsJobHandle = jobHandle;
            _workerUrl = url;
            _enrollKey = key;
            logger.LogInformation("Started isolated local IntoChat.OS.Sandbox on {Url} (pid={Pid}, wrapper={Wrapper}).", url, proc.Id, psi.FileName);
            return (url, key);
        }
        finally
        {
            _gate.Release();
        }
    }

    internal static ProcessStartInfo BuildWorkerStartInfo(
        string sandboxDllPath,
        string workerUrl,
        SandboxOptions options,
        OSPlatform? platformOverride = null,
        Func<string, bool>? fileExists = null,
        string? dotnetExecutableOverride = null,
        IReadOnlyDictionary<string, string?>? hostEnvironment = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sandboxDllPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(workerUrl);
        ArgumentNullException.ThrowIfNull(options);

        var platform = platformOverride ?? GetCurrentPlatform();
        var exists = fileExists ?? File.Exists;
        var fullDllPath = Path.GetFullPath(sandboxDllPath);
        var sandboxDir = Path.GetDirectoryName(fullDllPath)
            ?? throw new InvalidOperationException($"Unable to determine directory for '{sandboxDllPath}'.");
        var dotnetExe = dotnetExecutableOverride ?? ResolveDotnetExecutable(platform, exists, hostEnvironment);
        var allowlistedEnv = BuildAllowlistedEnvironment(workerUrl, platform, dotnetExe, hostEnvironment);

        ProcessStartInfo psi;
        if (platform == OSPlatform.Linux)
        {
            var bwrapPath = ResolveLinuxBwrapPath(options.LinuxSandboxWrapperPath, exists);
            if (bwrapPath is not null)
            {
                psi = BuildLinuxBwrapStartInfo(bwrapPath, dotnetExe, fullDllPath, sandboxDir, allowlistedEnv);
            }
            else if (options.RequireOsIsolation)
            {
                throw new InvalidOperationException(
                    "OS process isolation is required (SandboxOptions.RequireOsIsolation=true), but 'bwrap' (bubblewrap) was not found on Linux.");
            }
            else
            {
                logger?.LogWarning("Linux 'bwrap' wrapper was not found and RequireOsIsolation=false; launching sandbox worker without OS namespace isolation.");
                psi = BuildDirectDotnetStartInfo(dotnetExe, fullDllPath, sandboxDir);
            }
        }
        else if (platform == OSPlatform.OSX)
        {
            const string sandboxExecPath = "/usr/bin/sandbox-exec";
            if (exists(sandboxExecPath))
            {
                psi = BuildMacOsSandboxStartInfo(sandboxExecPath, dotnetExe, fullDllPath, sandboxDir, allowlistedEnv);
            }
            else if (options.RequireOsIsolation)
            {
                throw new InvalidOperationException(
                    "OS process isolation is required (SandboxOptions.RequireOsIsolation=true), but '/usr/bin/sandbox-exec' was not found on macOS.");
            }
            else
            {
                logger?.LogWarning("macOS '/usr/bin/sandbox-exec' was not found and RequireOsIsolation=false; launching sandbox worker without OS sandbox profile.");
                psi = BuildDirectDotnetStartInfo(dotnetExe, fullDllPath, sandboxDir);
            }
        }
        else if (platform == OSPlatform.Windows)
        {
            psi = BuildDirectDotnetStartInfo(dotnetExe, fullDllPath, sandboxDir);
        }
        else
        {
            if (options.RequireOsIsolation)
            {
                throw new InvalidOperationException(
                    $"OS process isolation is required (SandboxOptions.RequireOsIsolation=true), but platform '{platform}' is not supported.");
            }

            psi = BuildDirectDotnetStartInfo(dotnetExe, fullDllPath, sandboxDir);
        }

        psi.UseShellExecute = false;
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.CreateNoWindow = true;

        // Scrub all inherited host environment variables and populate ONLY the minimal allowlisted set.
        psi.Environment.Clear();
        foreach (var (k, v) in allowlistedEnv)
        {
            psi.Environment[k] = v;
        }

        return psi;
    }

    internal static Dictionary<string, string> BuildAllowlistedEnvironment(
        string workerUrl,
        OSPlatform platform,
        string dotnetExecutable,
        IReadOnlyDictionary<string, string?>? hostEnvironment = null)
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ASPNETCORE_URLS"] = workerUrl,
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_EnableDiagnostics"] = "0",
            ["DOTNET_NOLOGO"] = "1",
        };

        var dotnetDir = Path.IsPathRooted(dotnetExecutable) ? Path.GetDirectoryName(dotnetExecutable) : null;
        var dotnetRoot = GetHostEnv("DOTNET_ROOT", hostEnvironment);
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            env["DOTNET_ROOT"] = dotnetRoot;
        }

        if (platform == OSPlatform.Windows)
        {
            var systemRoot = GetHostEnv("SystemRoot", hostEnvironment);
            if (!string.IsNullOrWhiteSpace(systemRoot))
            {
                env["SystemRoot"] = systemRoot;
            }

            var comspec = GetHostEnv("COMSPEC", hostEnvironment);
            if (!string.IsNullOrWhiteSpace(comspec))
            {
                env["COMSPEC"] = comspec;
            }

            var temp = GetHostEnv("TEMP", hostEnvironment) ?? GetHostEnv("TMP", hostEnvironment);
            if (!string.IsNullOrWhiteSpace(temp))
            {
                env["TEMP"] = temp;
                env["TMP"] = temp;
            }

            var sys32 = string.IsNullOrWhiteSpace(systemRoot) ? @"C:\Windows\System32" : Path.Combine(systemRoot, "System32");
            env["PATH"] = string.IsNullOrWhiteSpace(dotnetDir) ? sys32 : $"{dotnetDir};{sys32}";
        }
        else
        {
            env["LANG"] = "C.UTF-8";
            env["TMPDIR"] = "/tmp";
            const string minimalPath = "/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin";
            env["PATH"] = string.IsNullOrWhiteSpace(dotnetDir) ? minimalPath : $"{dotnetDir}:{minimalPath}";
        }

        return env;
    }

    private static ProcessStartInfo BuildDirectDotnetStartInfo(string dotnetExe, string fullDllPath, string sandboxDir)
    {
        var psi = new ProcessStartInfo(dotnetExe)
        {
            WorkingDirectory = sandboxDir,
        };
        psi.ArgumentList.Add(fullDllPath);
        psi.ArgumentList.Add(EnrollKeyStdinArg);
        return psi;
    }

    private static ProcessStartInfo BuildLinuxBwrapStartInfo(
        string bwrapPath,
        string dotnetExe,
        string fullDllPath,
        string sandboxDir,
        IReadOnlyDictionary<string, string> allowlistedEnv)
    {
        var psi = new ProcessStartInfo(bwrapPath);
        var args = psi.ArgumentList;

        args.Add("--clearenv");
        args.Add("--unshare-pid");
        args.Add("--unshare-ipc");
        args.Add("--unshare-uts");
        args.Add("--die-with-parent");
        args.Add("--new-session");

        // Read-only system runtime mounts only (no host home/secrets/writeable host mounts).
        args.Add("--ro-bind"); args.Add("/usr"); args.Add("/usr");
        args.Add("--ro-bind-try"); args.Add("/lib"); args.Add("/lib");
        args.Add("--ro-bind-try"); args.Add("/lib64"); args.Add("/lib64");
        args.Add("--ro-bind-try"); args.Add("/bin"); args.Add("/bin");
        args.Add("--ro-bind-try"); args.Add("/sbin"); args.Add("/sbin");
        args.Add("--ro-bind-try"); args.Add("/etc/alternatives"); args.Add("/etc/alternatives");
        args.Add("--ro-bind-try"); args.Add("/etc/ld.so.cache"); args.Add("/etc/ld.so.cache");
        args.Add("--ro-bind-try"); args.Add("/etc/ssl"); args.Add("/etc/ssl");
        args.Add("--ro-bind-try"); args.Add("/etc/resolv.conf"); args.Add("/etc/resolv.conf");

        // Read-only access to the sandbox runtime directory only.
        args.Add("--ro-bind"); args.Add(sandboxDir); args.Add(sandboxDir);

        // If dotnet is installed outside /usr (e.g. custom DOTNET_ROOT), mount it read-only.
        var dotnetDir = Path.IsPathRooted(dotnetExe) ? Path.GetDirectoryName(dotnetExe) : null;
        if (!string.IsNullOrWhiteSpace(dotnetDir) && !IsUnderStandardSystemDir(dotnetDir) && !string.Equals(dotnetDir, sandboxDir, StringComparison.Ordinal))
        {
            args.Add("--ro-bind"); args.Add(dotnetDir); args.Add(dotnetDir);
        }

        if (allowlistedEnv.TryGetValue("DOTNET_ROOT", out var dotnetRoot)
            && !string.IsNullOrWhiteSpace(dotnetRoot)
            && !IsUnderStandardSystemDir(dotnetRoot)
            && !string.Equals(dotnetRoot, dotnetDir, StringComparison.Ordinal)
            && !string.Equals(dotnetRoot, sandboxDir, StringComparison.Ordinal))
        {
            args.Add("--ro-bind"); args.Add(dotnetRoot); args.Add(dotnetRoot);
        }

        args.Add("--proc"); args.Add("/proc");
        args.Add("--dev"); args.Add("/dev");
        args.Add("--tmpfs"); args.Add("/tmp");
        args.Add("--chdir"); args.Add(sandboxDir);

        foreach (var (k, v) in allowlistedEnv)
        {
            args.Add("--setenv");
            args.Add(k);
            args.Add(v);
        }

        args.Add("--");
        args.Add(dotnetExe);
        args.Add(fullDllPath);
        args.Add(EnrollKeyStdinArg);
        return psi;
    }

    private static ProcessStartInfo BuildMacOsSandboxStartInfo(
        string sandboxExecPath,
        string dotnetExe,
        string fullDllPath,
        string sandboxDir,
        IReadOnlyDictionary<string, string> allowlistedEnv)
    {
        var dotnetDir = Path.IsPathRooted(dotnetExe) ? Path.GetDirectoryName(dotnetExe) : null;
        var sb = new StringBuilder();
        sb.Append("(version 1)(deny default)");
        sb.Append("(allow process-exec process-fork signal sysctl-read mach-lookup)");
        sb.Append("(allow file-read* (subpath \"/usr\") (subpath \"/System\") (subpath \"/Library\") (subpath \"/private/var/db\") (literal \"/dev/null\") (literal \"/dev/urandom\") (literal \"/dev/random\"))");
        sb.Append($"(allow file-read* (subpath \"{EscapeSbplPath(sandboxDir)}\"))");
        if (!string.IsNullOrWhiteSpace(dotnetDir))
        {
            sb.Append($"(allow file-read* (subpath \"{EscapeSbplPath(dotnetDir)}\"))");
        }

        if (allowlistedEnv.TryGetValue("DOTNET_ROOT", out var dotnetRoot) && !string.IsNullOrWhiteSpace(dotnetRoot))
        {
            sb.Append($"(allow file-read* (subpath \"{EscapeSbplPath(dotnetRoot)}\"))");
        }

        sb.Append("(allow file-read* file-write* (subpath \"/tmp\") (subpath \"/private/tmp\"))");
        sb.Append("(allow network-inbound (local ip \"localhost:*\"))");
        sb.Append("(allow network-outbound (remote ip \"localhost:*\"))");

        var psi = new ProcessStartInfo(sandboxExecPath)
        {
            WorkingDirectory = sandboxDir,
        };
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(sb.ToString());
        psi.ArgumentList.Add("--");
        psi.ArgumentList.Add(dotnetExe);
        psi.ArgumentList.Add(fullDllPath);
        psi.ArgumentList.Add(EnrollKeyStdinArg);
        return psi;
    }

    private static string EscapeSbplPath(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private static bool IsUnderStandardSystemDir(string path)
        => path.StartsWith("/usr/", StringComparison.Ordinal)
            || string.Equals(path, "/usr", StringComparison.Ordinal)
            || path.StartsWith("/bin/", StringComparison.Ordinal)
            || string.Equals(path, "/bin", StringComparison.Ordinal)
            || path.StartsWith("/sbin/", StringComparison.Ordinal)
            || string.Equals(path, "/sbin", StringComparison.Ordinal);

    private static string? ResolveLinuxBwrapPath(string? configuredPath, Func<string, bool> fileExists)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return fileExists(configuredPath) ? configuredPath : null;
        }

        foreach (var candidate in new[] { "/usr/bin/bwrap", "/bin/bwrap", "/usr/local/bin/bwrap" })
        {
            if (fileExists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string ResolveDotnetExecutable(OSPlatform platform, Func<string, bool> fileExists, IReadOnlyDictionary<string, string?>? hostEnvironment)
    {
        var exeName = platform == OSPlatform.Windows ? "dotnet.exe" : "dotnet";
        var dotnetRoot = GetHostEnv("DOTNET_ROOT", hostEnvironment);
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            var candidate = Path.Combine(dotnetRoot, exeName);
            if (fileExists(candidate))
            {
                return candidate;
            }
        }

        if (platform != OSPlatform.Windows)
        {
            foreach (var candidate in new[] { "/usr/bin/dotnet", "/usr/local/bin/dotnet" })
            {
                if (fileExists(candidate))
                {
                    return candidate;
                }
            }
        }

        return exeName;
    }

    private static string? GetHostEnv(string name, IReadOnlyDictionary<string, string?>? hostEnvironment)
    {
        if (hostEnvironment is not null)
        {
            return hostEnvironment.TryGetValue(name, out var val) ? val : null;
        }

        return Environment.GetEnvironmentVariable(name);
    }

    private static OSPlatform GetCurrentPlatform()
    {
        if (OperatingSystem.IsLinux()) { return OSPlatform.Linux; }
        if (OperatingSystem.IsMacOS()) { return OSPlatform.OSX; }
        if (OperatingSystem.IsWindows()) { return OSPlatform.Windows; }
        return OSPlatform.Create("UNKNOWN");
    }

    private static async Task WaitForReadyAsync(Process proc, string url, StringBuilder stderr, IHttpClientFactory httpClientFactory, CancellationToken ct)
    {
        var http = httpClientFactory.CreateClient("SandboxWorker");
        var healthUri = new Uri($"{url}/healthz", UriKind.Absolute);
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(15))
        {
            ct.ThrowIfCancellationRequested();
            if (proc.HasExited)
            {
                string errText;
                lock (stderr) { errText = stderr.ToString(); }
                throw new InvalidOperationException($"IntoChat.OS.Sandbox exited prematurely with code {proc.ExitCode}. {errText}");
            }

            try
            {
                using var resp = await http.GetAsync(healthUri, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Still binding Kestrel
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                // Probe timeout
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
        }

        string timeoutErr;
        lock (stderr) { timeoutErr = stderr.ToString(); }
        throw new TimeoutException($"IntoChat.OS.Sandbox did not become ready at {healthUri} within 15s. {timeoutErr}");
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process is { HasExited: false } proc)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* best-effort teardown */ }
                proc.Dispose();
            }

            CloseWindowsJobHandle(ref _windowsJobHandle);
            _process = null;
            _workerUrl = null;
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private static string? ResolveSandboxAssemblyPath()
    {
        var baseDir = AppContext.BaseDirectory;
        var direct = Path.Combine(baseDir, "IntoChat.OS.Sandbox.dll");
        if (File.Exists(direct)) { return direct; }

        for (var dir = new DirectoryInfo(baseDir); dir is not null; dir = dir.Parent)
        {
            foreach (var cfg in new[] { "release", "debug" })
            {
                var candidate = Path.Combine(dir.FullName, "artifacts", "bin", "IntoChat.Sandbox", cfg, "IntoChat.OS.Sandbox.dll");
                if (File.Exists(candidate)) { return candidate; }
            }
        }

        return null;
    }

    private static int AllocateFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    // Windows Job Object isolation (AOT-compatible LibraryImport P/Invoke, invoked only when OperatingSystem.IsWindows()).
    private const int JobObjectBasicUiRestrictionsClass = 4;
    private const int JobObjectExtendedLimitInformationClass = 9;
    private const uint JobObjectLimitActiveProcess = 0x00000008;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;
    private const uint JobObjectUiLimitAll = 0x000000FF;

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInformation
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInformation
    {
        public JobObjectBasicLimitInformation BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicUiRestrictions
    {
        public uint UiRestrictionsClass;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObject(nint lpJobAttributes, string? lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetInformationJobObject(nint hJob, int jobObjectInfoClass, nint lpJobObjectInfo, uint cbJobObjectInfoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    private static unsafe nint TryAttachWindowsRestrictedJobObject(Process proc, bool requireOsIsolation, ILogger logger)
    {
        var job = CreateJobObject(0, null);
        if (job == 0)
        {
            if (requireOsIsolation)
            {
                throw new InvalidOperationException($"Failed to create Windows Job Object for sandbox worker (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            logger.LogWarning("Failed to create Windows Job Object for sandbox worker and RequireOsIsolation=false.");
            return 0;
        }

        try
        {
            var ext = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation
                {
                    LimitFlags = JobObjectLimitKillOnJobClose | JobObjectLimitActiveProcess,
                    ActiveProcessLimit = 1,
                },
            };

            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformationClass, (nint)(&ext), (uint)sizeof(JobObjectExtendedLimitInformation)))
            {
                throw new InvalidOperationException($"Failed to configure Windows Job Object limits (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            var ui = new JobObjectBasicUiRestrictions { UiRestrictionsClass = JobObjectUiLimitAll };
            if (!SetInformationJobObject(job, JobObjectBasicUiRestrictionsClass, (nint)(&ui), (uint)sizeof(JobObjectBasicUiRestrictions)))
            {
                throw new InvalidOperationException($"Failed to configure Windows Job Object UI restrictions (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            if (!AssignProcessToJobObject(job, proc.Handle))
            {
                throw new InvalidOperationException($"Failed to assign sandbox worker to Windows Job Object (Win32 error {Marshal.GetLastPInvokeError()}).");
            }

            return job;
        }
        catch when (!requireOsIsolation)
        {
            CloseHandle(job);
            logger.LogWarning("Failed to apply Windows Job Object isolation and RequireOsIsolation=false.");
            return 0;
        }
        catch
        {
            CloseHandle(job);
            throw;
        }
    }

    private static void CloseWindowsJobHandle(ref nint handle)
    {
        if (handle != 0)
        {
            if (OperatingSystem.IsWindows())
            {
                _ = CloseHandle(handle);
            }

            handle = 0;
        }
    }
}
