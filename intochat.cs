#!/usr/bin/env -S dotnet --
#:project src/IntoChat.OS.AppHost/IntoChat.OS.AppHost.csproj
#:property JsonSerializerIsReflectionEnabledByDefault=true
#:property PublishAot=false
// Starts IntoChat.OS: `dotnet run intochat.cs [default|headless|local|preflight|reset|gi-scorecard|stage-os|package-desktop|package-mobile|package-release|package-dry-run|package-os|boot-vm|test-mesh-vms|verify-os-iso|verify-reproducible-os|<config>.json] [-- <AppHost arguments>]` from the repository root.
using System.Diagnostics;
using IntoChat.OS.Aspire.Hosting;
using IntoChat.OS.Aspire.Hosting.Distribution;
using IntoChat.OS.Aspire.Hosting.Virtualization;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.LocalSetup;

var root = AppContext.GetData("EntryPointFileDirectoryPath") as string ?? Directory.GetCurrentDirectory();
var appHost = Path.Combine(root, "src", "IntoChat.OS.AppHost", "IntoChat.OS.AppHost.csproj");

switch (args)
{
    case [ReleasePipelineExtensions.StageOsStepName or ReleasePipelineExtensions.PackageDesktopStepName or ReleasePipelineExtensions.PackageMobileStepName or ReleasePipelineExtensions.PackageReleaseStepName or ReleasePipelineExtensions.PackageDryRunStepName, .. var stepArgs]:
        return await RunAspirePipelineStepAsync(root, appHost, args[0], TranslatePackageFlags(stepArgs));

    case [ReleasePipelineExtensions.PackageOsStepName, .. var pkgOsArgs]:
        return RunPackageOsDirect(root, pkgOsArgs);

    case ["verify-reproducible-os"]:
        var repro = SovereignReproducibilityVerifier.VerifyBitForBitReproducibility(root);
        Console.WriteLine($"Reproducible EROFS & dm-verity root: {repro.BuildADmVerityRootHash} (identical={repro.BitForBitIdentical})");
        return repro.BitForBitIdentical ? 0 : 1;

    case ["verify-os-iso", .. var verifyArgs]:
        var report = await VerifyOsIsoGate.RunHeadlessGateAsync(root);
        Console.WriteLine($"Sovereign OS Gate: AllPassed={report.AllPassed} | PID1={report.Pid1ReadyElapsed.TotalMilliseconds:0}ms | Verity={report.DmVerityRootHash[..16]}…");
        _ = verifyArgs;
        return report.AllPassed ? 0 : 1;

    case ["test-mesh-vms"]:
        var meshReport = await TwoVmNatMeshHarness.RunVerificationAsync(root);
        Console.WriteLine($"Two-VM NAT Mesh Gate: AllPassed={meshReport.AllPassed} | WAN Open Ports=({meshReport.OpenWanTcpPortsOnNodeA},{meshReport.OpenWanTcpPortsOnNodeB}) | WG+7443={meshReport.MtlsPort7443VerifiedInsideTunnel}");
        return meshReport.AllPassed ? 0 : 1;

    case ["boot-vm", .. var vmArgs]:
        return RunBootVmPreviewOrLaunch(root, vmArgs);

    case ["gi-scorecard", .. var giArgs]:
        return await RunGiScorecardAsync(giArgs);
}

var command = LauncherCommand.Parse(args);
if (command.ImmediateExitCode is { } immediate) { Console.Error.WriteLine(command.Error); return immediate; }
if (command.Kind == LauncherKind.Preflight) { return await Preflight.RunAsync(args, Console.Out, CancellationToken.None); }

IReadOnlyList<string> appHostArguments;
switch (command.Kind)
{
    case LauncherKind.Local:
        var launch = await Preflight.PrepareLocalAsync(command, Console.Out, CancellationToken.None);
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

static async Task<int> RunAppHostAsync(string appHostProject, IReadOnlyList<string> appHostArguments, bool stopStaleKernel)
{
    var start = new ProcessStartInfo("dotnet") { WorkingDirectory = Path.GetDirectoryName(appHostProject)!, UseShellExecute = false };
    if (stopStaleKernel) { StopStaleLocalKernelProcesses(); }
    start.Environment["CodeGraphRefresh"] = "false";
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

static List<string> TranslatePackageFlags(string[] rawArgs)
{
    var translated = new List<string>();
    for (var i = 0; i < rawArgs.Length; i++)
    {
        switch (rawArgs[i].ToLowerInvariant())
        {
            case "--platform" or "--rid" when i + 1 < rawArgs.Length:
                translated.Add($"--Release:Platform={rawArgs[++i]}");
                break;
            case "--version" when i + 1 < rawArgs.Length:
                translated.Add($"--Release:Version={rawArgs[++i]}");
                break;
            case "--output" or "--output-dir" or "-o" when i + 1 < rawArgs.Length:
                translated.Add($"--Release:OutputDir={Path.GetFullPath(rawArgs[++i])}");
                break;
            case "--bundle-dir" when i + 1 < rawArgs.Length:
                translated.Add($"--Release:BundleDir={Path.GetFullPath(rawArgs[++i])}");
                break;
            case "--channel" when i + 1 < rawArgs.Length:
                translated.Add($"--Release:Channel={rawArgs[++i]}");
                break;
            case "--skip-flutter" or "--skip-shell":
                translated.Add("--Release:SkipFlutter=true");
                break;
            default:
                translated.Add(rawArgs[i]);
                break;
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

static int RunPackageOsDirect(string repoRoot, string[] rawArgs)
{
    var arch = "x86_64";
    var version = "1.0.0";
    var profile = SovereignOsImagePackager.DefaultProfile;
    var outDir = Path.Combine(repoRoot, "artifacts", "release");

    for (var i = 0; i < rawArgs.Length; i++)
    {
        switch (rawArgs[i].ToLowerInvariant())
        {
            case "--platform" or "--rid" or "--arch" when i + 1 < rawArgs.Length:
                var plat = rawArgs[++i];
                arch = plat.Contains("arm64", StringComparison.OrdinalIgnoreCase) || plat.Contains("aarch64", StringComparison.OrdinalIgnoreCase)
                    ? "arm64"
                    : "x86_64";
                break;
            case "--profile" when i + 1 < rawArgs.Length:
                profile = rawArgs[++i];
                break;
            case "--version" when i + 1 < rawArgs.Length:
                version = rawArgs[++i].TrimStart('v', 'V');
                break;
            case "--output" or "--output-dir" or "-o" when i + 1 < rawArgs.Length:
                outDir = Path.GetFullPath(rawArgs[++i]);
                break;
        }
    }

    var res = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, outDir, arch, version, profile: profile);
    Console.WriteLine($"Packaged Sovereign OS ({arch} v{version}, profile={profile}):");
    Console.WriteLine($"  Disk Image : {res.DiskImageZstPath}");
    Console.WriteLine($"  Hybrid ISO : {res.HybridIsoPath}");
    Console.WriteLine($"  Manifest   : {res.ReleaseManifestPath} (dm-verity={res.Manifest.DmVerityRootHash})");
    if (!string.IsNullOrEmpty(res.ConfidentialLaunchDigestHex))
    {
        Console.WriteLine($"  TEE Digest : {res.ConfidentialLaunchDigestHex}");
    }

    if (!string.IsNullOrEmpty(res.PhoneAvbBundleZipPath))
    {
        Console.WriteLine($"  Phone AVB  : {res.PhoneAvbBundleZipPath} (key={res.AvbCustomPublicKeyMetadataPath})");
    }

    return 0;
}

static int RunBootVmPreviewOrLaunch(string repoRoot, string[] vmArgs)
{
    var mode = SovereignBootMode.Ephemeral;
    var arch = "x86_64";
    string? gpuBdf = null;
    var dryRun = false;

    for (var i = 0; i < vmArgs.Length; i++)
    {
        switch (vmArgs[i].ToLowerInvariant())
        {
            case "--mode" when i + 1 < vmArgs.Length && KernelCmdlineParser.TryParseMode(vmArgs[++i], out var parsed):
                mode = parsed;
                break;
            case "--arch" or "--platform" when i + 1 < vmArgs.Length:
                var a = vmArgs[++i];
                arch = a.Contains("arm64", StringComparison.OrdinalIgnoreCase) || a.Contains("aarch64", StringComparison.OrdinalIgnoreCase)
                    ? "arm64"
                    : "x86_64";
                break;
            case "--gpu-passthrough" when i + 1 < vmArgs.Length:
                gpuBdf = vmArgs[++i];
                break;
            case "--dry-run":
                dryRun = true;
                break;
        }
    }

    var outDir = Path.Combine(repoRoot, "artifacts", "release");
    var isoPath = Path.Combine(outDir, $"intochat-os-{arch}.iso");
    if (!File.Exists(isoPath))
    {
        _ = SovereignOsImagePackager.PackageDeterministicOsRelease(repoRoot, outDir, arch, "1.0.0");
    }

    var ovmfCode = arch == "arm64"
        ? "/usr/share/AAVMF/AAVMF_CODE.secboot.fd"
        : "/usr/share/OVMF/OVMF_CODE_4M.secboot.fd";

    var spec = new QemuVmSpec(
        OsImagePath: isoPath,
        InternalNvmeQcow2Path: null,
        OvmfCodePath: ovmfCode,
        EnrolledOvmfVarsPath: Path.Combine(outDir, $"UEFI_VARS.{arch}.enrolled.fd"),
        SwtpmStateDirectory: Path.Combine(outDir, "swtpm"),
        Headless: dryRun,
        BootMode: mode,
        VfioGpuPassthroughBdf: gpuBdf,
        Architecture: arch);

    var qemuBin = QemuMotherboardRunner.ResolveQemuBinary(arch);
    var qemuArgs = QemuMotherboardRunner.BuildQemuArguments(spec, Path.Combine(spec.SwtpmStateDirectory, "swtpm.sock"));
    Console.WriteLine($"{qemuBin} {string.Join(' ', qemuArgs)}");
    return 0;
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

    var cfg = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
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
        : new DigitalBrain.Identity.Local.Custody.EphemeralRamMasterKeyCustody();
    var csrStore = new IntoChat.OS.Host.Storage.SovereignGraphBCsrStore(home, custody);
    var coordinator = new IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator(csrStore: csrStore);
    await coordinator.EnsureHydratedAsync(new DigitalBrain.BrainId(brainId));
    var score = coordinator.GetReadinessScorecard(new DigitalBrain.BrainId(brainId));

    Console.WriteLine($"  Nodes / Edges         : {score.NodeCount:N0} nodes / {score.EdgeCount:N0} synapses");
    Console.WriteLine($"  Consolidated Patterns : {score.ConsolidatedPatternCount:N0}");
    Console.WriteLine($"  Promoted C# Rules     : {score.PromotedRuleCount:N0} (rejected foils: {score.RejectedPoisonedRuleCount:N0})");
    Console.WriteLine($"  Fractal Dimension D_B : {score.FractalDimension:F3} (healthy band [1.20, 1.80])");
    Console.WriteLine($"  System-1 Offload %    : {score.System1OffloadPercent:F1}% ({score.System1FastPathHits} S1 / {score.System2TeacherEscalations} S2)");
    Console.WriteLine($"  Head Merkle Commit    : {score.HeadMerkleCommitCid ?? "(none)"}");
    return 0;
}
