#!/usr/bin/env -S dotnet --
#:project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
// Starts IntoChat.OS: `dotnet run intochat.cs [default|headless|local|preflight|reset|gi-scorecard|stage-os|package-desktop|package-mobile|package-release|package-dry-run|package-os|boot-vm|verify-reproducible-os|verify-os-iso|test-mesh-vms|<config>.json] [-- <AppHost arguments>]` from the repository root.
using System.Diagnostics;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.LocalSetup;
using Microsoft.Extensions.Configuration;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var appHost = Path.Combine(root, "src", "IntoChat.OS.AppHost", "IntoChat.OS.AppHost.csproj");

switch (args)
{
    case [ReleasePipelineExtensions.StageOsStepName or ReleasePipelineExtensions.PackageDesktopStepName or ReleasePipelineExtensions.PackageMobileStepName or ReleasePipelineExtensions.PackageReleaseStepName or ReleasePipelineExtensions.PackageDryRunStepName, .. var stepArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, args[0], TranslateStepFlags(stepArgs, StepFlags.PackageValues, StepFlags.PackageSwitches));

    // Thin aliases: every release/gate command runs the same Aspire pipeline step the AppHost defines, instead of
    // duplicating packaging logic here. --platform/--arch/--version/--output/--profile/--mode map to Release:* config.
    case [ReleasePipelineExtensions.PackageOsStepName, .. var pkgOsArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.PackageOsStepName, TranslateStepFlags(pkgOsArgs, StepFlags.PackageOsValues));

    case ["verify-os-iso" or ReleasePipelineExtensions.VerifyReproducibleOsStepName, .. var reproArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.VerifyReproducibleOsStepName, TranslateStepFlags(reproArgs, StepFlags.BootValues, StepFlags.BootSwitches));

    case [ReleasePipelineExtensions.BootVmStepName, .. var vmArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, ReleasePipelineExtensions.BootVmStepName, TranslateStepFlags(vmArgs, StepFlags.BootValues, StepFlags.BootSwitches));

    case ["test-mesh-vms", .. var meshArgs]:
        return await RunMeshVmTestsAsync(root, meshArgs);

    case ["gi-scorecard", .. var giArgs]:
        return await RunGiScorecardAsync(giArgs);

    case ["ensure-local-models", .. var ensureModelArgs]:
        return await IntoChat.OS.Modules.AI.Models.LocalModelReadinessBootstrap.RunAsync(ensureModelArgs, Console.Out, CancellationToken.None);

    case ["ensure-companions", .. var compArgs]:
        return await IntoChat.OS.Release.Distribution.CompanionToolchainBootstrap.RunCliAsync(root, compArgs, Console.Out, CancellationToken.None);

    case ["skill", .. var skillArgs]:
        return await IntoChat.OS.Modules.Apps.SkillCliBootstrap.RunAsync(
            skillArgs,
            Console.Out,
            Console.Error,
            static async (endpoint, payloadUtf8, bearerToken, ct) =>
            {
                using var http = new HttpClient();
                using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new ByteArrayContent(payloadUtf8),
                };
                req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
                if (!string.IsNullOrWhiteSpace(bearerToken))
                {
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearerToken);
                }

                using var resp = await http.SendAsync(req, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                return ((int)resp.StatusCode, body);
            },
            CancellationToken.None);
}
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

static async Task<int> RunAspirePipelineStepAsync(string repoRoot, string appHostProject, string stepName, IReadOnlyList<string> extraArgs)
{
    var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
    psi.Environment["CodeGraphRefresh"] = "false";
    foreach (var arg in (string[])["tool", "run", "aspire", "--", "do", stepName, "--apphost", appHostProject, "--non-interactive", "--nologo", "--"])
    {
        psi.ArgumentList.Add(arg);
    }
    foreach (var arg in extraArgs) { psi.ArgumentList.Add(arg); }

    using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Could not start 'dotnet tool run aspire'. Run 'dotnet tool restore' first.");
    await proc.WaitForExitAsync();
    return proc.ExitCode;
}

static async Task<int> RunMeshVmTestsAsync(string repoRoot, string[] extraArgs)
{
    var integrationProject = Path.Combine(repoRoot, "tests", "IntoChat.OS.Tests.Integration", "IntoChat.OS.Tests.Integration.csproj");
    var psi = new ProcessStartInfo("dotnet") { WorkingDirectory = repoRoot, UseShellExecute = false };
    psi.Environment["CodeGraphRefresh"] = "false";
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

static List<string> TranslateStepFlags(
    string[] rawArgs,
    IReadOnlyDictionary<string, Func<string, string>> valueFlags,
    IReadOnlyDictionary<string, string>? switchFlags = null)
{
    var translated = new List<string>();
    for (var i = 0; i < rawArgs.Length; i++)
    {
        var key = rawArgs[i].ToLowerInvariant();
        if (valueFlags.TryGetValue(key, out var mapValue) && i + 1 < rawArgs.Length)
        {
            translated.Add(mapValue(rawArgs[++i]));
        }
        else if (switchFlags is not null && switchFlags.TryGetValue(key, out var mappedSwitch))
        {
            translated.Add(mappedSwitch);
        }
        else
        {
            translated.Add(rawArgs[i]);
        }
    }
    return translated;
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
                    proc.WaitForExit(3000);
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

static async Task<int> RunGiScorecardAsync(string[] giArgs)
{
    string? url = null;
    string? homePath = null;
    var brainId = "owner";
    string? masterKeyBase64 = Environment.GetEnvironmentVariable("INTOCHAT_MASTER_KEY_BASE64");

    for (var i = 0; i < giArgs.Length; i++)
    {
        switch (giArgs[i].ToLowerInvariant())
        {
            case "--url" when i + 1 < giArgs.Length:
                url = giArgs[++i];
                break;
            case "--home" when i + 1 < giArgs.Length:
                homePath = giArgs[++i];
                break;
            case "--brain" when i + 1 < giArgs.Length:
                brainId = giArgs[++i];
                break;
            case "--master-key" when i + 1 < giArgs.Length:
                masterKeyBase64 = giArgs[++i];
                break;
        }
    }

    if (!string.IsNullOrWhiteSpace(url))
    {
        using var http = new HttpClient();
        var endpoint = url.TrimEnd('/') + "/ai/gi/scorecard";
        var json = await http.GetStringAsync(endpoint);
        Console.WriteLine(json);
        return 0;
    }

    var cfgDict = new Dictionary<string, string?>();
    if (!string.IsNullOrWhiteSpace(homePath))
    {
        cfgDict[IntoChat.OS.Host.Configuration.IntoChatOSNames.HomeKey] = homePath;
    }

    var cfg = new ConfigurationBuilder()
        .AddInMemoryCollection(cfgDict)
        .Build();
    var home = IntoChat.OS.Host.Strategies.SovereignHome.Resolve(cfg);
    var csrPath = home.BrainGraphBCsrPath(brainId);

    Console.WriteLine($"=== Jarvis Node-GI Readiness Scorecard ({brainId}) ===");
    Console.WriteLine($"  Home Root   : {home.RootPath} ({home.Mode})");
    Console.WriteLine($"  GraphB CSR  : {csrPath} (exists={File.Exists(csrPath)})");

    if (!File.Exists(csrPath))
    {
        Console.WriteLine("  Status      : Cold start (0 persisted Graph B synapses yet).");
        return 0;
    }

    var custody = !string.IsNullOrWhiteSpace(masterKeyBase64)
        ? (DigitalBrain.Identity.Local.Custody.IMasterKeyCustody)new DigitalBrain.Identity.Local.Custody.ConfiguredMasterKeyCustody(Convert.FromBase64String(masterKeyBase64))
        : null;
    var csrStore = new IntoChat.OS.Host.Storage.SovereignGraphBCsrStore(home, custody);
    var coordinator = new IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator(csrStore: csrStore);
    await coordinator.EnsureHydratedAsync(new DigitalBrain.BrainId(brainId));
    var score = coordinator.GetReadinessScorecard(new DigitalBrain.BrainId(brainId));

    Console.WriteLine($"  Nodes / Edges         : {score.KnotCount:N0} nodes / {score.EdgeCount:N0} synapses");
    Console.WriteLine($"  Consolidated Patterns : {score.ConsolidatedPatternCount:N0}");
    Console.WriteLine($"  Promoted C# Rules     : {score.PromotedRuleCount:N0} (rejected foils: {score.RejectedPoisonedRuleCount:N0})");
    Console.WriteLine($"  Fractal Dimension D_B : {score.FractalDimension:F3} (healthy band [1.20, 1.80])");
    Console.WriteLine($"  System-1 Offload %    : {score.System1OffloadPercent:F1}% ({score.System1FastPathHits} S1 / {score.System2TeacherEscalations} S2)");
    Console.WriteLine($"  Head Merkle Commit    : {score.HeadMerkleCommitCid ?? "(none)"}");
    return 0;
}

file static class StepFlags
{
    public static readonly IReadOnlyDictionary<string, Func<string, string>> PackageValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--platform"] = static v => $"--Release:Platform={v}",
        ["--rid"] = static v => $"--Release:Platform={v}",
        ["--version"] = static v => $"--Release:Version={v}",
        ["--output"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--output-dir"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["-o"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--bundle-dir"] = static v => $"--Release:BundleDir={Path.GetFullPath(v)}",
        ["--channel"] = static v => $"--Release:Channel={v}",
    };

    public static readonly IReadOnlyDictionary<string, string> PackageSwitches = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--skip-flutter"] = "--Release:SkipFlutter=true",
        ["--skip-shell"] = "--Release:SkipFlutter=true",
    };

    public static readonly IReadOnlyDictionary<string, Func<string, string>> PackageOsValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--platform"] = static v => $"--Release:Platform={v}",
        ["--rid"] = static v => $"--Release:Platform={v}",
        ["--arch"] = static v => $"--Release:Platform={(v.Contains("arm64", StringComparison.OrdinalIgnoreCase) || v.Contains("aarch64", StringComparison.OrdinalIgnoreCase) ? "sovereign-arm64" : "sovereign-x64")}",
        ["--profile"] = static v => $"--Release:Profile={v}",
        ["--version"] = static v => $"--Release:Version={v.TrimStart('v', 'V')}",
        ["--output"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["--output-dir"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
        ["-o"] = static v => $"--Release:OutputDir={Path.GetFullPath(v)}",
    };

    public static readonly IReadOnlyDictionary<string, Func<string, string>> BootValues = new Dictionary<string, Func<string, string>>(StringComparer.Ordinal)
    {
        ["--mode"] = static v => $"--Release:BootMode={v}",
        ["--arch"] = static v => $"--Release:Architecture={v}",
        ["--platform"] = static v => $"--Release:Architecture={v}",
        ["--gpu-passthrough"] = static v => $"--Release:GpuPassthroughBdf={v}",
    };

    public static readonly IReadOnlyDictionary<string, string> BootSwitches = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["--dry-run"] = "--Release:DryRun=true",
        ["--require-all-invariants"] = "--Release:RequireAllInvariants=true",
    };
}

file sealed class HttpClientMessageHandler(HttpClient client) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
}
