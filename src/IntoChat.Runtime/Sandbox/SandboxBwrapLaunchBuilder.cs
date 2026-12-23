using IntoChat.Host.Execution;
using IntoChat.Host.Http;

namespace IntoChat.Kernel.Sandbox;

internal static class SandboxBwrapLaunchBuilder
{
    public static LocalSandboxLaunchCommand ResolveLaunchCommand(string assemblyPath, string contractsDirectory, bool? isWindows = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        var windows = isWindows ?? OperatingSystem.IsWindows();
        var arguments = new List<string>(6);
        string fileName;
        if (TryResolveApphostExecutable(assemblyPath, windows, out var apphostPath))
        {
            fileName = apphostPath;
        }
        else
        {
            fileName = ResolveDotNetExecutable();
            arguments.Add("exec");
            arguments.Add(assemblyPath);
        }

        if (windows) { arguments.Add("--urls"); arguments.Add("http://127.0.0.1:0"); }
        if (!string.IsNullOrWhiteSpace(contractsDirectory)) { arguments.Add("--contracts-dir"); arguments.Add(contractsDirectory); }
        return new LocalSandboxLaunchCommand(fileName, [.. arguments]);
    }

    public static HostProcessRequest BuildProcessRequest(
        LocalSandboxLaunchCommand command, string assemblyPath, string contractsDirectory, string sessionWorkingDirectory,
        string enrollKey, string? kernelCallbackUrl = null, bool? isWindows = null, IReadOnlyList<string>? workspaceRoots = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionWorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(enrollKey);

        var windows = isWindows ?? OperatingSystem.IsWindows();
        var cleanEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SANDBOX_ENROLL_KEY"] = enrollKey };
        AddAssemblyAndNetworkBindings(assemblyPath, sessionWorkingDirectory, windows, cleanEnvironment);
        AddContractsAndKernelCallback(contractsDirectory, kernelCallbackUrl, cleanEnvironment);
        AddDotNetAndWorkspaceRoots(workspaceRoots, cleanEnvironment);
        return new HostProcessRequest(command.FileName, command.Arguments)
        {
            WorkingDirectory = sessionWorkingDirectory,
            Environment = cleanEnvironment,
            KillWithParent = true,
        };
    }

    private static void AddAssemblyAndNetworkBindings(
        string assemblyPath, string sessionWorkingDirectory, bool windows, Dictionary<string, string> env)
    {
        _ = assemblyPath;
        if (windows) { env["ASPNETCORE_URLS"] = "http://127.0.0.1:0"; return; }
        var socketDir = Path.Combine(Path.GetFullPath(sessionWorkingDirectory), "ipc");
        CreateOwnerSocketDirectory(socketDir);
        env["SANDBOX_UNIX_SOCKET"] = Path.Combine(socketDir, "worker.sock");
    }

    private static void CreateOwnerSocketDirectory(string socketDir)
    {
        if (OperatingSystem.IsWindows()) { _ = Directory.CreateDirectory(socketDir); return; }
        const UnixFileMode ownerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        _ = Directory.CreateDirectory(socketDir, ownerDir);
        File.SetUnixFileMode(socketDir, ownerDir);
    }

    private static void AddContractsAndKernelCallback(
        string contractsDirectory, string? kernelCallbackUrl, Dictionary<string, string> env)
    {
        if (!string.IsNullOrWhiteSpace(contractsDirectory))
        {
            var fullContractsDir = Path.GetFullPath(contractsDirectory);
            if (Directory.Exists(fullContractsDir))
            {
                env["SANDBOX_CONTRACTS_DIR"] = fullContractsDir;
            }
        }

        if (string.IsNullOrWhiteSpace(kernelCallbackUrl)) { return; }
        env["SANDBOX_KERNEL_URL"] = kernelCallbackUrl;
        if (UnixSocketReadinessProbe.TryExtractSocketPath(kernelCallbackUrl, out var edgeSocketPath))
        {
            env["SANDBOX_KERNEL_UDS"] = edgeSocketPath;
        }
    }

    private static void AddDotNetAndWorkspaceRoots(
        IReadOnlyList<string>? workspaceRoots, Dictionary<string, string> env)
    {
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot) && Directory.Exists(dotnetRoot))
        {
            env["DOTNET_ROOT"] = Path.GetFullPath(dotnetRoot);
        }

        if (workspaceRoots is not { Count: > 0 }) { return; }
        var mounted = workspaceRoots
            .Where(static r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Select(Path.GetFullPath)
            .ToList();
        if (mounted.Count > 0) { env["SANDBOX_WORKSPACE_ROOTS"] = string.Join(Path.PathSeparator, mounted); }
    }

    private static bool TryResolveApphostExecutable(string assemblyOrExecutablePath, bool isWindows, out string executablePath)
    {
        if (!string.Equals(Path.GetExtension(assemblyOrExecutablePath), ".dll", StringComparison.OrdinalIgnoreCase))
        {
            executablePath = File.Exists(assemblyOrExecutablePath) ? Path.GetFullPath(assemblyOrExecutablePath) : string.Empty;
            return executablePath.Length > 0;
        }

        var directory = Path.GetDirectoryName(assemblyOrExecutablePath);
        var baseName = Path.GetFileNameWithoutExtension(assemblyOrExecutablePath);
        if (!string.IsNullOrWhiteSpace(directory) && !string.IsNullOrWhiteSpace(baseName))
        {
            var candidate = Path.Combine(directory, isWindows ? baseName + ".exe" : baseName);
            if (File.Exists(candidate)) { executablePath = Path.GetFullPath(candidate); return true; }
        }

        executablePath = string.Empty;
        return false;
    }

    private static string ResolveDotNetExecutable()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) && string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot))
        {
            var candidate = Path.Combine(dotnetRoot, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
            if (File.Exists(candidate)) { return candidate; }
        }

        return "dotnet";
    }
}
