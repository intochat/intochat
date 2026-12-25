#!/usr/bin/env -S dotnet --
#:project os/IntoChat.OS/IntoChat.OS.csproj
#:project os/IntoChat.Kernel/IntoChat.Kernel.csproj
#:property AssemblyName=IntoChat.Launcher
#:property PackageId=IntoChat.Launcher
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
using System.Diagnostics;
using IntoChat.LocalSetup;
using IntoChat.OS.Supervisor;
using IntoChat.Provisioning.Software;
using IntoChat.Software;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var osProject = Path.Combine(root, "os", "IntoChat.OS", "IntoChat.OS.csproj");
var runtimeProject = Path.Combine(root, "os", "IntoChat.Kernel", "IntoChat.Kernel.csproj");
var appHost = Path.Combine(root, "tools", "IntoChat.Aspire", "IntoChat.Aspire.csproj");

Task<int>? directStep = args switch
{
    ["software", "list"] => Task.FromResult(ListSoftwarePackages(root)),
    ["inspect", var targetId] => Task.FromResult(InspectSoftwarePackage(root, targetId)),
    ["status"] or ["os", "status"] => ShowOperatingSystemStatusAsync(),
    ["os", .. var osArgs] => RunProjectAsync(osProject, osArgs, stopStaleKernel: false),
    [LauncherStepFlags.StageOsStepName or LauncherStepFlags.PackageDesktopStepName or LauncherStepFlags.PackageMobileStepName or LauncherStepFlags.PackageReleaseStepName or LauncherStepFlags.PackageDryRunStepName, .. var stepArgs] =>
        RunAspirePipelineStepAsync(root, appHost, args[0], LauncherStepFlags.Translate(stepArgs, LauncherStepFlags.PackageValues, LauncherStepFlags.PackageSwitches)),
    ["test-mesh-vms", .. var meshArgs] =>
        RunMeshVmTestsAsync(root, meshArgs),
    ["gi-scorecard", .. var giArgs] =>
        GiScorecardCommand.RunAsync(giArgs, Console.Out),
    ["ensure-local-models", .. var ensureModelArgs] =>
        LocalModelReadinessCommand.RunAsync(ensureModelArgs, Console.Out, CancellationToken.None),
    ["skill", .. var skillArgs] =>
        IntoChat.Modules.Apps.SkillCliBootstrap.RunAsync(skillArgs, Console.Out, Console.Error, PostSkillRequestAsync, CancellationToken.None),
    _ => null,
};
if (directStep is not null)
{
    return await directStep;
}

var useAspire = args.Any(static a => string.Equals(a, "--aspire", StringComparison.OrdinalIgnoreCase));
var filteredArgs = args.Where(static a => !string.Equals(a, "--aspire", StringComparison.OrdinalIgnoreCase)).ToArray();

return await EnsureLocalDotnetToolsAndRunAsync(root, async () =>
{
    var command = LauncherCommand.Parse(filteredArgs);
    if (command.ImmediateExitCode is { } immediate) { Console.Error.WriteLine(command.Error); return immediate; }

    if (!useAspire && command.Kind is LauncherKind.Default or LauncherKind.Local or LauncherKind.Headless)
    {
        return await RunProjectAsync(runtimeProject, command.AppHostArguments(), stopStaleKernel: true);
    }

    IReadOnlyList<string> appHostArguments = command.Kind switch
    {
        LauncherKind.Reset => ["do", "reset", .. command.Remaining],
        LauncherKind.ConfigFile when !File.Exists(Path.GetFullPath(command.ProfileWord!)) => [],
        _ => command.AppHostArguments(),
    };
    if (command.Kind == LauncherKind.ConfigFile && appHostArguments.Count == 0)
    {
        Console.Error.WriteLine($"Config file '{Path.GetFullPath(command.ProfileWord!)}' does not exist.");
        return 2;
    }

    var targetProject = useAspire || command.Kind is LauncherKind.Reset or LauncherKind.Preflight ? appHost : runtimeProject;
    return await RunProjectAsync(targetProject, appHostArguments, stopStaleKernel: true);
}, syncTools: useAspire && (filteredArgs is ["preflight" or "local", ..] or []));

static async Task<int> ShowOperatingSystemStatusAsync()
{
    var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
    await using var os = new OperatingSystemHost(new OperatingSystemBootOptions(home));
    var doc = os.LockStore.Read();
    Console.WriteLine($"IntoChat.OS Supervisor (Home={home}, ActiveSoftware={doc.Entries.Count})");
    foreach (var entry in doc.Entries.Values.OrderBy(static e => e.FullName, StringComparer.Ordinal))
    {
        Console.WriteLine($"  {entry.FullName,-28} {entry.ActiveRevision,-16} {entry.MerkleRootCid}");
    }
    return 0;
}

static int ListSoftwarePackages(string repoRoot)
{
    var discovered = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"));
    foreach (var pkg in discovered)
    {
        Console.WriteLine($"{pkg.Descriptor.Id.FullName,-28} v{pkg.Descriptor.Version,-10} [{pkg.Descriptor.Isolation}] {pkg.Descriptor.Title}");
    }
    return 0;
}

static int InspectSoftwarePackage(string repoRoot, string targetId)
{
    var id = SoftwareId.Parse(targetId);
    var pkg = SoftwareCatalog.Discover(Path.Combine(repoRoot, "software"))
        .FirstOrDefault(item => item.Descriptor.Id == id);
    if (pkg is null)
    {
        Console.Error.WriteLine($"Software package '{id}' was not found under software/.");
        return 1;
    }
    Console.WriteLine(SoftwareManifestCodec.SerializeDescriptor(pkg.Descriptor));
    return 0;
}

static async Task<(int StatusCode, string Body)> PostSkillRequestAsync(string endpoint, byte[] payloadUtf8, string? bearerToken, CancellationToken ct)
{
    using var http = IntoChat.Capabilities.Http.Egress.OwnedClient(
        IntoChat.Capabilities.Http.EgressPolicy.LoopbackAllowed,
        IntoChat.Capabilities.Http.EgressHost.OwnMachine);
    using var req = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new ByteArrayContent(payloadUtf8) };
    req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    if (!string.IsNullOrWhiteSpace(bearerToken))
    {
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearerToken);
    }

    using var resp = await http.SendAsync(req, ct);
    return ((int)resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
}

static async Task<int> RunAspirePipelineStepAsync(string repoRoot, string appHostProject, string stepName, IReadOnlyList<string> extraArgs)
{
    await SyncLocalDotnetToolsAsync(repoRoot);
    var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
    foreach (var arg in (string[])["tool", "run", "aspire", "--", "do", stepName, "--apphost", appHostProject, "--non-interactive", "--nologo", "--"])
    {
        psi.ArgumentList.Add(arg);
    }
    foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }

    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start 'dotnet tool run aspire'.");
    await proc.WaitForExitAsync();
    return proc.ExitCode;
}

static async Task<int> EnsureLocalDotnetToolsAndRunAsync(string repoRoot, Func<Task<int>> action, bool syncTools)
{
    if (syncTools && !string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
    {
        await SyncLocalDotnetToolsAsync(repoRoot);
    }

    return await action();
}

static async Task SyncLocalDotnetToolsAsync(string repoRoot)
{
    var manifest = Path.Combine(repoRoot, ".config", "dotnet-tools.json");
    if (!File.Exists(manifest)) { return; }

    await RunDotnetToolCommandBestEffortAsync(repoRoot, ["tool", "restore", "--verbosity", "quiet"]);
    if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Environment.GetEnvironmentVariable("INTOCHAT_SKIP_TOOL_AUTO_UPDATE"), "1", StringComparison.OrdinalIgnoreCase))
    {
        return;
    }

    await RunDotnetToolCommandBestEffortAsync(repoRoot, ["tool", "update", "vpk", "--local", "--verbosity", "quiet"]);
    await RunDotnetToolCommandBestEffortAsync(repoRoot, ["tool", "update", "aspire.cli", "--local", "--prerelease", "--verbosity", "quiet"]);
}

static async Task RunDotnetToolCommandBestEffortAsync(string repoRoot, string[] toolArgs)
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

static async Task<int> RunMeshVmTestsAsync(string repoRoot, string[] extraArgs)
{
    var integrationProject = Path.Combine(repoRoot, "tests", "IntoChat.Tests.Integration", "IntoChat.Tests.Integration.csproj");
    var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
    foreach (var arg in (string[])["test", "--project", integrationProject, "-c", "Release", "--", "--filter-class", "IntoChat.Tests.Integration.Mesh.SovereignMeshTwoNodeLiveFacts"])
    {
        psi.ArgumentList.Add(arg);
    }
    foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }

    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start 'dotnet test' for mesh VM verification.");
    await proc.WaitForExitAsync();
    return proc.ExitCode;
}

static async Task<int> RunProjectAsync(string projectPath, IReadOnlyList<string> projectArguments, bool stopStaleKernel)
{
    var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(projectPath)!, UseShellExecute = false };
    if (stopStaleKernel) { StopStaleLocalKernelProcesses(); }
    var assemblyName = Path.GetFileNameWithoutExtension(projectPath);
    var prebuiltDll = Path.Combine(AppContext.BaseDirectory, $"{assemblyName}.dll");
    if (File.Exists(prebuiltDll))
    {
        start.ArgumentList.Add(prebuiltDll);
    }
    else
    {
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("--no-build");
        start.ArgumentList.Add("--project");
        start.ArgumentList.Add(projectPath);
        start.ArgumentList.Add("--");
    }
    foreach (var argument in projectArguments) { start.ArgumentList.Add(argument); }

    using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {projectPath}.");
    Console.CancelKeyPress += (_, press) => press.Cancel = true;
    await process.WaitForExitAsync();
    return process.ExitCode;
}

static void StopStaleLocalKernelProcesses()
{
    foreach (var name in new[] { "IntoChat.OS", "IntoChat.Kernel", "IntoChat.Sandbox", "IntoChat.Aspire" })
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
