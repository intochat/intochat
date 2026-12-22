#!/usr/bin/env -S dotnet --
#:project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
using System.Diagnostics;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.LocalSetup;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var appHost = Path.Combine(root, "src", "IntoChat.OS.AppHost", "IntoChat.OS.AppHost.csproj");

switch (args)
{
    case [ReleasePipelineExtensions.StageOsStepName or ReleasePipelineExtensions.PackageDesktopStepName or ReleasePipelineExtensions.PackageMobileStepName or ReleasePipelineExtensions.PackageReleaseStepName or ReleasePipelineExtensions.PackageDryRunStepName, .. var stepArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, args[0], LauncherStepFlags.Translate(stepArgs, LauncherStepFlags.PackageValues, LauncherStepFlags.PackageSwitches));

    case [ReleasePipelineExtensions.PackageOsStepName, .. var pkgOsArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.PackageOsStepName, LauncherStepFlags.Translate(pkgOsArgs, LauncherStepFlags.PackageOsValues));

    case ["verify-os-iso" or ReleasePipelineExtensions.VerifyReproducibleOsStepName, .. var reproArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.VerifyReproducibleOsStepName, LauncherStepFlags.Translate(reproArgs, LauncherStepFlags.BootValues, LauncherStepFlags.BootSwitches));

    case [ReleasePipelineExtensions.BootVmStepName, .. var vmArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.BootVmStepName, LauncherStepFlags.Translate(vmArgs, LauncherStepFlags.BootValues, LauncherStepFlags.BootSwitches));

    case ["test-mesh-vms", .. var meshArgs]:
        return await RunMeshVmTestsAsync(root, meshArgs);

    case ["gi-scorecard", .. var giArgs]:
        return await GiScorecardCommand.RunAsync(giArgs, Console.Out);

    case ["ensure-local-models", .. var ensureModelArgs]:
        return await IntoChat.OS.Modules.AI.Models.LocalModelReadinessBootstrap.RunAsync(ensureModelArgs, Console.Out, CancellationToken.None);

    case ["ensure-companions", .. var compArgs]:
        return await IntoChat.OS.Release.Distribution.CompanionToolchainBootstrap.RunCliAsync(root, compArgs, Console.Out, CancellationToken.None);

    case ["skill", .. var skillArgs]:
        return await IntoChat.OS.Modules.Apps.SkillCliBootstrap.RunAsync(skillArgs, Console.Out, Console.Error, PostSkillRequestAsync, CancellationToken.None);
}

return await EnsureLocalDotnetToolsAndRunAsync(root, async () =>
{
    var command = LauncherCommand.Parse(args);
    if (command.ImmediateExitCode is { } immediate) { Console.Error.WriteLine(command.Error); return immediate; }
    var modelHooks = new PreflightModelHooks(
        static (output, ct) => IntoChat.OS.Modules.AI.Models.LocalModelReadinessBootstrap.RunAsync([], output, ct),
        static (http, endpoint, model, ct) => IntoChat.OS.Modules.Devices.OllamaRuntime.Pull(
            new HttpClientMessageHandler(http),
            endpoint,
            new IntoChat.OS.Modules.AI.Models.ModelId(model),
            ct));
    Preflight.ConfigureModelHooks(modelHooks);
    if (command.Kind == LauncherKind.Preflight) { return await Preflight.RunAsync(args, Console.Out, CancellationToken.None, modelHooks); }

    IReadOnlyList<string> appHostArguments;
    switch (command.Kind)
    {
        case LauncherKind.Local:
            var launch = await Preflight.PrepareLocalAsync(command, Console.Out, CancellationToken.None, modelHooks);
            if (launch.ExitCode != 0) { return launch.ExitCode; }
            appHostArguments = launch.Arguments;
            break;
        case LauncherKind.Reset:
            appHostArguments = ["do", "reset", .. command.Remaining];
            break;
        case LauncherKind.ConfigFile when !File.Exists(Path.GetFullPath(command.ProfileWord!)):
            Console.Error.WriteLine($"Config file '{Path.GetFullPath(command.ProfileWord!)}' does not exist.");
            return 2;
        default:
            appHostArguments = command.AppHostArguments();
            break;
    }

    return await RunAppHostAsync(appHost, appHostArguments, stopStaleKernel: true);
}, syncTools: args is ["preflight" or "local", ..] or []);

static async Task<(int StatusCode, string Body)> PostSkillRequestAsync(string endpoint, byte[] payloadUtf8, string? bearerToken, CancellationToken ct)
{
    using var http = new HttpClient();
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
    var integrationProject = Path.Combine(repoRoot, "tests", "IntoChat.OS.Tests.Integration", "IntoChat.OS.Tests.Integration.csproj");
    var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
    foreach (var arg in (string[])["test", "--project", integrationProject, "-c", "Release", "--", "--filter-class", "IntoChat.OS.Tests.Integration.Mesh.SovereignMeshTwoNodeLiveFacts"])
    {
        psi.ArgumentList.Add(arg);
    }
    foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }

    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start 'dotnet test' for mesh VM verification.");
    await proc.WaitForExitAsync();
    return proc.ExitCode;
}

static async Task<int> RunAppHostAsync(string appHostProject, IReadOnlyList<string> appHostArguments, bool stopStaleKernel)
{
    var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(appHostProject)!, UseShellExecute = false };
    if (stopStaleKernel) { StopStaleLocalKernelProcesses(); }
    start.ArgumentList.Add("run");
    start.ArgumentList.Add("--project");
    start.ArgumentList.Add(appHostProject);
    start.ArgumentList.Add("--");
    foreach (var argument in appHostArguments) { start.ArgumentList.Add(argument); }

    using var appHostProcess = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {appHostProject}.");
    Console.CancelKeyPress += (_, press) => press.Cancel = true;
    await appHostProcess.WaitForExitAsync();
    return appHostProcess.ExitCode;
}

static void StopStaleLocalKernelProcesses()
{
    foreach (var name in new[] { "IntoChat.OS.Kernel", "IntoChat.OS.AppHost" })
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

file sealed class HttpClientMessageHandler(HttpClient client) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
}
