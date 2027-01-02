using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using IntoChat.Boot.Contracts;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Connectors.Http;
using IntoChat.Host.Execution;
using IntoChat.OS.Supervisor;

namespace IntoChat.LocalSetup;

internal static class LocalDesktopSession
{
    private const string DefaultKernelUrl = "http://localhost:5310";
    private static readonly string[] StaleProcessNames =
    [
        "IntoChat.OS",
        "IntoChat",
        "IntoChat.Kernel",
        "IntoChat.Sandbox",
        "IntoChat.Aspire",
        "intochat_os_flutter",
    ];

    public static async Task<int> RunKernelWithUiAsync(
        string repoRoot,
        string kernelProject,
        IReadOnlyList<string> kernelArgs,
        bool launchUi)
    {
        StopStaleProcesses();

        var presenceToken = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
        var presenceHash = PresenceProof.ComputeTokenHash(presenceToken);
        var kernelBaseUrl = ResolveKernelBaseUrl(kernelArgs);

        var sovereignHome = SupervisedProcessStart.ResolveHome(kernelArgs);
        var home = sovereignHome.ForChildProcess;
        var kernelStart = CreateDotnetRunStartInfo(kernelProject, SupervisedProcessStart.WithHome(kernelArgs, sovereignHome), productionOnly: true);
        kernelStart.Environment[PresenceProof.TokenHashEnvironmentVariable] = presenceHash;
        kernelStart.Environment[SupervisedProcessStart.HomeVariable] = home;

        using var kernel = Process.Start(kernelStart)
            ?? throw new InvalidOperationException($"Could not start '{kernelProject}'.");

        Process? flutter = null;
        string? definesDir = null;
        using var cts = new CancellationTokenSource();

        void CancelHandler(object? _, ConsoleCancelEventArgs press)
        {
            press.Cancel = true;
            cts.Cancel();
            TryKillTree(flutter);
            TryKillTree(kernel);
        }
        Console.CancelKeyPress += CancelHandler;

        try
        {
            var uiDir = Path.Combine(repoRoot, "ui");
            if (!launchUi || !File.Exists(Path.Combine(uiDir, "pubspec.yaml")))
            {
                await kernel.WaitForExitAsync(cts.Token);
                return kernel.ExitCode;
            }

            var healthy = await WaitForKernelHealthAsync(kernelBaseUrl, kernel, cts.Token);
            if (!healthy)
            {
                return kernel.HasExited ? kernel.ExitCode : 1;
            }

            (definesDir, var definesPath) = WritePresenceDefinesFile(presenceToken);
            flutter = StartFlutterDesktop(uiDir, home, kernelBaseUrl, definesPath);
            if (flutter is null)
            {
                await kernel.WaitForExitAsync(cts.Token);
                return kernel.ExitCode;
            }

            var kernelExit = kernel.WaitForExitAsync(cts.Token);
            var flutterExit = flutter.WaitForExitAsync(cts.Token);
            var first = await Task.WhenAny(kernelExit, flutterExit);
            return first == flutterExit ? flutter.ExitCode : kernel.ExitCode;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        finally
        {
            Console.CancelKeyPress -= CancelHandler;
            TryKillTree(flutter);
            TryKillTree(kernel);
            flutter?.Dispose();
            TryDeleteDirectory(definesDir);
        }
    }

    public static async Task<int> RunProjectAsync(
        string projectPath,
        IReadOnlyList<string> projectArgs,
        bool stopStale,
        bool productionOnly = false,
        bool useDnxAspireCli = false)
    {
        if (stopStale) { StopStaleProcesses(); }
        var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
        var prebuiltDll = Path.Combine(AppContext.BaseDirectory, $"{assemblyName}.dll");
        var start = File.Exists(prebuiltDll)
            ? CreateDotnetDllStartInfo(Path.GetDirectoryName(projectPath)!, prebuiltDll, projectArgs)
            : CreateDotnetRunStartInfo(projectPath, projectArgs, productionOnly);
        if (useDnxAspireCli)
        {
            start.Environment["AspireCliInvocationMode"] = "Dnx";
        }
        return await RunAndWaitAsync(start);
    }

    public static async Task<int> RunKernelSubcommandAsync(string repoRoot, string kernelProject, IReadOnlyList<string> kernelArgs)
    {
        string[] candidates =
        [
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "debug", "IntoChat.Kernel.dll"),
            Path.Combine(repoRoot, "artifacts", "bin", "IntoChat.Kernel", "release", "IntoChat.Kernel.dll"),
        ];
        if (candidates.FirstOrDefault(File.Exists) is { } prebuilt)
        {
            return await RunAndWaitAsync(CreateDotnetDllStartInfo(repoRoot, prebuilt, kernelArgs));
        }

        return await RunProjectAsync(kernelProject, kernelArgs, stopStale: false, productionOnly: true);
    }

    public static async Task<int> RunAspireAppHostAsync(string repoRoot, string appHostProject, IReadOnlyList<string> args, bool syncTools)
    {
        var hasToolManifest = File.Exists(Path.Combine(repoRoot, ".config", "dotnet-tools.json"));
        if (syncTools && !string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
        {
            await SyncLocalDotnetToolsAsync(repoRoot);
        }

        var useDnxCli = hasToolManifest && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AspireCliInvocationMode"));
        return await RunProjectAsync(appHostProject, args, stopStale: true, productionOnly: true, useDnxAspireCli: useDnxCli);
    }

    public static async Task<int> RunAspirePipelineStepAsync(string repoRoot, string appHostProject, string stepName, IReadOnlyList<string> extraArgs)
    {
        await SyncLocalDotnetToolsAsync(repoRoot);
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
        foreach (var arg in (string[])["tool", "run", "aspire", "--", "do", stepName, "--apphost", appHostProject, "--non-interactive", "--nologo", "--"])
        {
            psi.ArgumentList.Add(arg);
        }
        foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }
        return await RunAndWaitAsync(psi);
    }

    public static async Task<int> RunMeshVmTestsAsync(string repoRoot, string[] extraArgs)
    {
        var integrationProject = Path.Combine(repoRoot, "tests", "IntoChat.Tests.Integration", "IntoChat.Tests.Integration.csproj");
        var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
        foreach (var arg in (string[])["test", "--project", integrationProject, "-c", "Release", "--", "--filter-class", "IntoChat.Tests.Integration.Mesh.SovereignMeshTwoNodeLiveFacts"])
        {
            psi.ArgumentList.Add(arg);
        }
        foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }
        return await RunAndWaitAsync(psi);
    }

    public static void StopStaleProcesses()
    {
        foreach (var name in StaleProcessNames)
        {
            foreach (var proc in Process.GetProcessesByName(name))
            {
                try
                {
                    if (proc.Id != Environment.ProcessId)
                    {
                        proc.Kill(entireProcessTree: true);
                        _ = proc.WaitForExit(3000);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
                {
                    Trace.TraceWarning("Could not stop stale local process '{0}': {1}", name, ex.Message);
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
    }

    private static Process? StartFlutterDesktop(string uiDir, string home, string kernelBaseUrl, string definesPath)
    {
        var flutterCmd = ResolveFlutterCommand();
        var target = OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "windows";
        var start = new ProcessStartInfo(flutterCmd) { WorkingDirectory = uiDir, UseShellExecute = false };
        ChildEnvironmentPolicy.Scrub(start);
        start.Environment[SupervisedProcessStart.HomeVariable] = home;
        start.Environment["INTOCHATOS_UI_BASE"] = kernelBaseUrl;
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("-d");
        start.ArgumentList.Add(target);
        start.ArgumentList.Add($"--dart-define-from-file={definesPath}");

        Console.WriteLine($"Launching IntoChat Flutter Desktop ({target}) -> {kernelBaseUrl}");
        return Process.Start(start);
    }

    private static string ResolveFlutterCommand()
    {
        var configured = Environment.GetEnvironmentVariable("FLUTTER_COMMAND");
        if (!string.IsNullOrWhiteSpace(configured)) { return configured.Trim().Trim('"'); }

        var flutterRoot = Environment.GetEnvironmentVariable("FLUTTER_ROOT");
        var flutterBin = string.IsNullOrWhiteSpace(flutterRoot) ? null : Path.Combine(flutterRoot.Trim().Trim('"'), "bin");
        return ExecutableLocator.TryResolve("flutter", out var resolved, flutterBin) ? resolved : "flutter";
    }

    private static string ResolveKernelBaseUrl(IReadOnlyList<string> kernelArgs)
    {
        for (var i = 0; i < kernelArgs.Count; i++)
        {
            var arg = kernelArgs[i];
            if (arg.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase))
            {
                return FirstUrl(arg["--urls=".Length..]);
            }
            if (arg.Equals("--urls", StringComparison.OrdinalIgnoreCase) && i + 1 < kernelArgs.Count)
            {
                return FirstUrl(kernelArgs[i + 1]);
            }
        }

        var envUrls = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        return string.IsNullOrWhiteSpace(envUrls) ? DefaultKernelUrl : FirstUrl(envUrls);
    }

    private static string FirstUrl(string raw)
        => raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0].TrimEnd('/');

    private static async Task<bool> WaitForKernelHealthAsync(string baseUrl, Process kernel, CancellationToken ct)
    {
        using var http = Egress.OwnedClient(EgressPolicy.LoopbackAllowed, EgressHost.OwnMachine);
        http.Timeout = TimeSpan.FromSeconds(2);
        var healthUri = new Uri($"{baseUrl}/health");
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (kernel.HasExited || ct.IsCancellationRequested) { return false; }
            try
            {
                using var resp = await http.GetAsync(healthUri, ct);
                if (resp.IsSuccessStatusCode) { return true; }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
            }

            await Task.Delay(500, ct);
        }

        return false;
    }

    private static (string DirectoryPath, string FilePath) WritePresenceDefinesFile(string presenceToken)
    {
        var directory = Directory.CreateTempSubdirectory("intochat-os-presence-").FullName;
        var path = Path.Combine(directory, "presence-defines.json");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var stream = new FileStream(path, options);
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteString("INTOCHAT_PRESENCE_TOKEN", presenceToken);
        writer.WriteEndObject();
        return (directory, path);
    }

    private static ProcessStartInfo CreateDotnetRunStartInfo(string projectPath, IReadOnlyList<string> args, bool productionOnly)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(projectPath)!, UseShellExecute = false };
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("--project");
        start.ArgumentList.Add(projectPath);
        if (productionOnly) { start.ArgumentList.Add("-p:IntoChatOSProductionOnly=true"); }
        start.ArgumentList.Add("--");
        foreach (var arg in args) { start.ArgumentList.Add(arg); }
        return start;
    }

    private static ProcessStartInfo CreateDotnetDllStartInfo(string workingDir, string dllPath, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo("dotnet") { WorkingDirectory = workingDir, UseShellExecute = false };
        start.ArgumentList.Add(dllPath);
        foreach (var arg in args) { start.ArgumentList.Add(arg); }
        return start;
    }

    private static async Task<int> RunAndWaitAsync(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start '{start.FileName}'.");
        Console.CancelKeyPress += (_, press) => press.Cancel = true;
        await process.WaitForExitAsync();
        return process.ExitCode;
    }

    private static async Task SyncLocalDotnetToolsAsync(string repoRoot)
    {
        if (!File.Exists(Path.Combine(repoRoot, ".config", "dotnet-tools.json"))) { return; }
        await RunBestEffortToolAsync(repoRoot, ["tool", "restore", "--verbosity", "quiet"]);
    }

    private static async Task RunBestEffortToolAsync(string repoRoot, string[] toolArgs)
    {
        try
        {
            var psi = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = repoRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var arg in toolArgs) { psi.ArgumentList.Add(arg); }
            using var proc = Process.Start(psi);
            if (proc is null) { return; }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (Exception ex) when (ex is OperationCanceledException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Trace.TraceWarning("Local dotnet tool sync skipped: {0}", ex.Message);
        }
    }

    private static void TryKillTree(Process? process)
    {
        if (process is null) { return; }
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                _ = process.WaitForExit(3000);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }
    }

    private static void TryDeleteDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) { return; }
        try
        {
            if (Directory.Exists(directory)) { Directory.Delete(directory, recursive: true); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
