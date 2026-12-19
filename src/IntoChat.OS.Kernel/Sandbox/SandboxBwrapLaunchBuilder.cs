using IntoChat.OS.Host.Execution;
using IntoChat.OS.Host.Http;

namespace IntoChat.OS.Kernel.Sandbox;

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

    public static ConfinementSpec BuildConfinementSpec(
        LocalSandboxLaunchCommand command, string assemblyPath, string contractsDirectory, string sessionWorkingDirectory,
        string enrollKey, string? kernelCallbackUrl = null, string? sandboxId = null, bool? isWindows = null, IReadOnlyList<string>? workspaceRoots = null)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionWorkingDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(enrollKey);

        var windows = isWindows ?? OperatingSystem.IsWindows();
        List<string> readOnlyPaths = [];
        List<string> readWritePaths = [];
        var cleanEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["SANDBOX_ENROLL_KEY"] = enrollKey };
        AddAssemblyAndNetworkBindings(assemblyPath, sessionWorkingDirectory, windows, readOnlyPaths, readWritePaths, cleanEnvironment);
        AddContractsAndKernelCallback(contractsDirectory, kernelCallbackUrl, readOnlyPaths, readWritePaths, cleanEnvironment);
        AddDotNetAndWorkspaceRoots(workspaceRoots, readOnlyPaths, readWritePaths, cleanEnvironment);
        var isTcpCallback = !string.IsNullOrWhiteSpace(kernelCallbackUrl) && !UnixSocketReadinessProbe.TryExtractSocketPath(kernelCallbackUrl, out _);
        return new ConfinementSpec(
            SandboxId: string.IsNullOrWhiteSpace(sandboxId) ? "sandbox-" + Guid.NewGuid().ToString("N")[..12] : sandboxId,
            ExecutablePath: command.FileName, Arguments: command.Arguments, WorkingDirectory: sessionWorkingDirectory,
            ReadOnlyPaths: readOnlyPaths, ReadWritePaths: readWritePaths, CleanEnvironment: cleanEnvironment,
            Network: windows || isTcpCallback ? NetworkPolicy.LoopbackOnly : NetworkPolicy.None,
            MaxMemoryBytes: workspaceRoots is { Count: > 0 } ? 4096L * 1024 * 1024 : 1024L * 1024 * 1024,
            MaxProcesses: 16, PreferAppContainer: false, UseLessPrivilegedAppContainer: false);
    }

    private static void AddAssemblyAndNetworkBindings(
        string assemblyPath, string sessionWorkingDirectory, bool windows,
        List<string> readOnlyPaths, List<string> readWritePaths, Dictionary<string, string> env)
    {
        var assemblyDir = Path.GetDirectoryName(Path.GetFullPath(assemblyPath));
        if (!string.IsNullOrWhiteSpace(assemblyDir) && Directory.Exists(assemblyDir)) { readOnlyPaths.Add(assemblyDir); }
        if (windows) { env["ASPNETCORE_URLS"] = "http://127.0.0.1:0"; return; }
        var socketDir = Path.Combine(Path.GetFullPath(sessionWorkingDirectory), "ipc");
        CreateOwnerSocketDirectory(socketDir);
        env["SANDBOX_UNIX_SOCKET"] = Path.Combine(socketDir, "worker.sock");
        readWritePaths.Add(socketDir);
    }

    private static void CreateOwnerSocketDirectory(string socketDir)
    {
        if (OperatingSystem.IsWindows()) { _ = Directory.CreateDirectory(socketDir); return; }
        const UnixFileMode ownerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        _ = Directory.CreateDirectory(socketDir, ownerDir);
        File.SetUnixFileMode(socketDir, ownerDir);
    }

    private static void AddContractsAndKernelCallback(
        string contractsDirectory, string? kernelCallbackUrl, List<string> readOnlyPaths, List<string> readWritePaths, Dictionary<string, string> env)
    {
        if (!string.IsNullOrWhiteSpace(contractsDirectory))
        {
            var fullContractsDir = Path.GetFullPath(contractsDirectory);
            if (Directory.Exists(fullContractsDir))
            {
                env["SANDBOX_CONTRACTS_DIR"] = fullContractsDir;
                AddUniquePath(readOnlyPaths, fullContractsDir);
            }
        }

        if (string.IsNullOrWhiteSpace(kernelCallbackUrl)) { return; }
        env["SANDBOX_KERNEL_URL"] = kernelCallbackUrl;
        if (UnixSocketReadinessProbe.TryExtractSocketPath(kernelCallbackUrl, out var edgeSocketPath))
        {
            env["SANDBOX_KERNEL_UDS"] = edgeSocketPath;
            if (Path.GetDirectoryName(edgeSocketPath) is { Length: > 0 } edgeDir) { AddUniquePath(readWritePaths, edgeDir); }
        }
    }

    private static void AddDotNetAndWorkspaceRoots(
        IReadOnlyList<string>? workspaceRoots, List<string> readOnlyPaths, List<string> readWritePaths, Dictionary<string, string> env)
    {
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrWhiteSpace(dotnetRoot) && Directory.Exists(dotnetRoot))
        {
            var fullDotnetRoot = Path.GetFullPath(dotnetRoot);
            env["DOTNET_ROOT"] = fullDotnetRoot;
            AddUniquePath(readOnlyPaths, fullDotnetRoot);
        }

        if (workspaceRoots is not { Count: > 0 }) { return; }
        var mounted = new List<string>(workspaceRoots.Count);
        foreach (var rawRoot in workspaceRoots.Where(static r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)))
        {
            var fullRoot = Path.GetFullPath(rawRoot);
            mounted.Add(fullRoot);
            AddUniquePath(readWritePaths, fullRoot);
        }

        if (mounted.Count > 0) { env["SANDBOX_WORKSPACE_ROOTS"] = string.Join(Path.PathSeparator, mounted); }
    }

    private static void AddUniquePath(List<string> paths, string fullPath)
    {
        if (!paths.Contains(fullPath, StringComparer.OrdinalIgnoreCase)) { paths.Add(fullPath); }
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
