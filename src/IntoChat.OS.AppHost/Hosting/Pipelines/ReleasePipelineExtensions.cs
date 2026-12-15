#pragma warning disable ASPIREPIPELINES001
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using IntoChat.OS.Host.Boot;
using IntoChat.OS.Release;
using IntoChat.OS.Release.Distribution;
using IntoChat.OS.Release.Virtualization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Registers Aspire pipeline steps for client distribution and the Sovereign OS gates. Every step delegates to
/// <see cref="ISovereignRelease"/>, resolved from the Aspire service provider; the AppHost only binds options.
/// <list type="bullet">
///   <item><c>stage-os</c>: 100% versionless composite desktop OS bundle assembly (<c>Desktop</c> + <c>os/Kernel</c> + <c>unithost/Sandbox</c> + <c>shell/Flutter</c>).</item>
///   <item><c>package-desktop</c>: Velopack installer &amp; delta auto-update feed packaging (<c>dependsOn: stage-os</c>).</item>
///   <item><c>package-mobile</c>: Native Flutter mobile client build (<c>android</c> APK / <c>ios</c> unsigned IPA).</item>
///   <item><c>package-release</c>: Unified dispatcher routing desktop platforms through Velopack and mobile platforms through Flutter.</item>
///   <item><c>package-os</c>: Deterministic Sovereign OS image packaging (3-mode GPT <c>.img.zst</c> + hybrid <c>.iso</c> + signed UKI + SBOM/SLSA).</item>
///   <item><c>package-dry-run</c>: Fast preflight validating packaging inputs across target platforms.</item>
///   <item><c>verify-os-iso</c>: Headless Sovereign OS boot/UKI/custody/DRM/NetNS/dm-verity gate (<c>VerifyOsIsoGate</c>).</item>
///   <item><c>verify-reproducible-os</c>: Bit-for-bit EROFS/dm-verity root reproducibility check.</item>
///   <item><c>test-mesh-vms</c>: Two-VM NAT WireGuard + <c>:7443</c> mTLS mesh verification harness.</item>
///   <item><c>boot-vm</c>: Sovereign OS QEMU motherboard preview (dry-run; prints the QEMU command line and exits).</item>
/// </list>
/// </summary>
public static class ReleasePipelineExtensions
{
    public const string StageOsStepName = "stage-os";
    public const string PackageDesktopStepName = "package-desktop";
    public const string PackageMobileStepName = "package-mobile";
    public const string PackageReleaseStepName = "package-release";
    public const string PackageDryRunStepName = "package-dry-run";
    public const string PackageOsStepName = SovereignOsImagePackager.PackageOsStepName;
    public const string VerifyOsIsoStepName = "verify-os-iso";
    public const string VerifyReproducibleOsStepName = "verify-reproducible-os";
    public const string TestMeshVmsStepName = "test-mesh-vms";
    public const string BootVmStepName = "boot-vm";

    public static IDistributedApplicationBuilder AddReleasePackagingPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddSingleton<ISovereignRelease, SovereignReleaseService>();

        builder.Pipeline.AddStep(PackageDryRunStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Validating packaging inputs for {options.Platform.ToToken()}",
                context.CancellationToken);

            var verified = await release.AssertPackagingInputsAsync(options, context.CancellationToken).ConfigureAwait(false);
            await task.SucceedAsync(
                $"Verified {verified.Length} packaging inputs for {options.Platform.ToToken()} (output: {options.ResolveOutputDir()}).",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(StageOsStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Staging versionless IntoChat OS desktop bundle ({options.Platform.ToToken()})",
                context.CancellationToken);

            var layout = await release.StageOsBundleAsync(options, context.CancellationToken).ConfigureAwait(false);
            await task.SucceedAsync($"Staged composite OS bundle at {layout.RootDir}.", context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageDesktopStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging {options.Platform.ToToken()} v{options.Stamp.Version} via Velopack",
                context.CancellationToken);

            await release.PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
            await task.SucceedAsync(
                $"Emitted Velopack installers, delta update feed, and release archives in {options.ResolveOutputDir()}.",
                context.CancellationToken);
        }, dependsOn: StageOsStepName);

        builder.Pipeline.AddStep(PackageMobileStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging Flutter mobile client ({options.Platform.ToToken()} v{options.Stamp.Version})",
                context.CancellationToken);

            await release.PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
            await task.SucceedAsync(
                $"Emitted {options.Platform.ToToken()} mobile release bundle in {options.ResolveOutputDir()}.",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageReleaseStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging IntoChat OS client release ({options.Platform.ToToken()} v{options.Stamp.Version})",
                context.CancellationToken);

            if (options.Platform.IsDesktop())
            {
                _ = await release.StageOsBundleAsync(options, context.CancellationToken).ConfigureAwait(false);
                await release.PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
            }
            else
            {
                await release.PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
            }

            await task.SucceedAsync(
                $"Packaged {options.Platform.ToToken()} v{options.Stamp.Version} into {options.ResolveOutputDir()}.",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageOsStepName, async context =>
        {
            var options = BindOptions(builder);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            var arch = options.Platform == ClientPlatform.SovereignArm64 ? "arm64" : "x86_64";
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging Sovereign OS 3-Mode GPT .img.zst + Hybrid .iso ({arch} v{options.Stamp.Version})",
                context.CancellationToken);

            var artifacts = await release.PackageOsAsync(options, context.CancellationToken).ConfigureAwait(false);

            await task.SucceedAsync(
                $"Emitted {Path.GetFileName(artifacts.DiskImageZstPath)}, {Path.GetFileName(artifacts.HybridIsoPath)}, and signed dm-verity manifest ({artifacts.Manifest.DmVerityRootHash[..12]}…).",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(VerifyOsIsoStepName, async context =>
        {
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                "Running Sovereign OS headless boot/UKI/custody/DRM/NetNS/dm-verity gate",
                context.CancellationToken);

            var report = await release.VerifyOsIsoGateAsync(RepoRoot(builder), context.CancellationToken).ConfigureAwait(false);
            if (!report.AllPassed)
            {
                throw new InvalidOperationException(
                    $"Sovereign OS gate failed: PID1={report.Pid1ReadyElapsed.TotalMilliseconds:0}ms AllPassed={report.AllPassed}.");
            }
            await task.SucceedAsync(
                $"Sovereign OS gate passed: PID1={report.Pid1ReadyElapsed.TotalMilliseconds:0}ms Verity={report.DmVerityRootHash[..16]}…",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(VerifyReproducibleOsStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync(
                "Verifying bit-for-bit EROFS and dm-verity root reproducibility",
                context.CancellationToken);
            var repro = SovereignReproducibilityVerifier.VerifyBitForBitReproducibility(RepoRoot(builder));
            if (!repro.BitForBitIdentical)
            {
                throw new InvalidOperationException(
                    $"Reproducibility gate failed: A={repro.BuildADmVerityRootHash} B={repro.BuildBDmVerityRootHash}.");
            }
            await task.SucceedAsync(
                $"Reproducible EROFS & dm-verity root: {repro.BuildADmVerityRootHash}",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(TestMeshVmsStepName, async context =>
        {
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                "Verifying two-VM NAT WireGuard + :7443 mTLS mesh",
                context.CancellationToken);
            var report = await release.VerifyMeshAsync(RepoRoot(builder), context.CancellationToken).ConfigureAwait(false);
            if (!report.AllPassed)
            {
                throw new InvalidOperationException(
                    $"Two-VM NAT mesh gate failed: WAN ports=({report.OpenWanTcpPortsOnNodeA},{report.OpenWanTcpPortsOnNodeB}) WG+7443={report.MtlsPort7443VerifiedInsideTunnel}.");
            }
            await task.SucceedAsync(
                $"Two-VM NAT mesh gate passed: WAN ports=({report.OpenWanTcpPortsOnNodeA},{report.OpenWanTcpPortsOnNodeB}) WG+7443={report.MtlsPort7443VerifiedInsideTunnel}",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(BootVmStepName, async context =>
        {
            var config = builder.Configuration;
            var spec = ParseBootVmOptions(config);
            var release = context.Services.GetRequiredService<ISovereignRelease>();
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Preparing Sovereign OS QEMU preview ({spec.Architecture}, mode={spec.BootMode})",
                context.CancellationToken);

            var prepared = await release.PrepareBootVmAsync(
                RepoRoot(builder),
                spec.BootMode,
                spec.Architecture,
                spec.GpuPassthroughBdf,
                context.CancellationToken).ConfigureAwait(false);
            var args = release.PreviewBootVmArguments(prepared);
            await task.SucceedAsync(string.Join(' ', args), context.CancellationToken);
        });

        return builder;
    }

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

    private static BootVmOptions ParseBootVmOptions(IConfiguration config)
    {
        var mode = SovereignBootMode.Ephemeral;
        if (config["Release:BootMode"] is { Length: > 0 } rawMode
            && KernelCmdlineParser.TryParseMode(rawMode, out var parsed))
        {
            mode = parsed;
        }
        var arch = SovereignReleaseService.NormalizeArchitecture(config["Release:Architecture"] ?? config["Release:Platform"] ?? "x86_64");
        return new BootVmOptions(arch, mode, config["Release:GpuPassthroughBdf"]);
    }

    private sealed record BootVmOptions(string Architecture, SovereignBootMode BootMode, string? GpuPassthroughBdf);

    internal static DistributionOptions BindOptions(IDistributedApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        var repoRoot = RepoRoot(builder);
        var platformRaw = cfg["Release:Platform"] ?? cfg["Release:Rid"];
        if (string.IsNullOrWhiteSpace(platformRaw) && cfg["Release:Architecture"] is { Length: > 0 } archRaw)
        {
            platformRaw = SovereignReleaseService.NormalizeArchitecture(archRaw) == "arm64" ? "sovereign-arm64" : "sovereign-x64";
        }
        var platform = ClientPlatformTargets.Parse(platformRaw);
        var stamp = new ReleaseStamp(
            version: cfg["Release:Version"] ?? Environment.GetEnvironmentVariable("INTOCHAT_VERSION"),
            channel: cfg["Release:Channel"] ?? Environment.GetEnvironmentVariable("INTOCHAT_CHANNEL"),
            publicDomain: cfg["Release:PublicDomain"] ?? Environment.GetEnvironmentVariable("INTOCHAT_PUBLIC_DOMAIN"));

        return new DistributionOptions
        {
            RepoRoot = repoRoot,
            Platform = platform,
            Configuration = cfg["Release:Configuration"] is { Length: > 0 } buildCfg ? buildCfg : "Release",
            SkipFlutter = cfg.GetValue<bool>("Release:SkipFlutter"),
            BundleDir = cfg["Release:BundleDir"],
            OutputDir = cfg["Release:OutputDir"],
            Profile = cfg["Release:Profile"],
            Stamp = stamp,
            Commit = cfg["Release:Commit"] ?? Environment.GetEnvironmentVariable("GITHUB_SHA"),
            OsImage = cfg["Release:OsImage"],
            SandboxImage = cfg["Release:SandboxImage"],
            DevBoxImage = cfg["Release:DevBoxImage"],
            DevSlotImage = cfg["Release:DevSlotImage"],
            AzureSigningEndpoint = cfg["Release:AzureSigningEndpoint"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ENDPOINT"),
            AzureSigningAccount = cfg["Release:AzureSigningAccount"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ACCOUNT"),
            AzureSigningProfile = cfg["Release:AzureSigningProfile"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_PROFILE"),
        };
    }
}
