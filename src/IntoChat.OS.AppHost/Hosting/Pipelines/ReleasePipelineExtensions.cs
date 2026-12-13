#pragma warning disable ASPIREPIPELINES001
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using IntoChat.OS.Aspire.Hosting.Distribution;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Registers Aspire pipeline steps for client distribution:
/// <list type="bullet">
///   <item><c>stage-os</c>: 100% versionless composite desktop OS bundle assembly (<c>Desktop</c> + <c>os/Kernel</c> + <c>unithost/Sandbox</c> + <c>shell/Flutter</c>).</item>
///   <item><c>package-desktop</c>: Velopack installer &amp; delta auto-update feed packaging (<c>dependsOn: stage-os</c>).</item>
///   <item><c>package-mobile</c>: Native Flutter mobile client build (<c>android</c> APK / <c>ios</c> unsigned IPA).</item>
///   <item><c>package-release</c>: Unified dispatcher routing desktop platforms through Velopack and mobile platforms through Flutter.</item>
///   <item><c>package-dry-run</c>: Fast preflight validating packaging inputs across target platforms.</item>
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

    public static IDistributedApplicationBuilder AddReleasePackagingPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Pipeline.AddStep(PackageDryRunStepName, async context =>
        {
            var options = BindOptions(builder);
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Validating packaging inputs for {options.Platform.ToToken()}",
                context.CancellationToken);

            var verified = OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);
            await task.SucceedAsync(
                $"Verified {verified.Length} packaging inputs for {options.Platform.ToToken()} (output: {options.ResolveOutputDir()}).",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(StageOsStepName, async context =>
        {
            var options = BindOptions(builder);
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Staging versionless IntoChat OS desktop bundle ({options.Platform.ToToken()})",
                context.CancellationToken);

            var layout = await OsBundleStage.StageAsync(options, context.CancellationToken);
            await task.SucceedAsync($"Staged composite OS bundle at {layout.RootDir}.", context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageDesktopStepName, async context =>
        {
            var options = BindOptions(builder);
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging {options.Platform.ToToken()} v{options.Stamp.Version} via Velopack",
                context.CancellationToken);

            await ClientDistributionPackager.PackDesktopAsync(options, context.CancellationToken);
            await task.SucceedAsync(
                $"Emitted Velopack installers, delta update feed, and release archives in {options.ResolveOutputDir()}.",
                context.CancellationToken);
        }, dependsOn: StageOsStepName);

        builder.Pipeline.AddStep(PackageMobileStepName, async context =>
        {
            var options = BindOptions(builder);
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging Flutter mobile client ({options.Platform.ToToken()} v{options.Stamp.Version})",
                context.CancellationToken);

            await ClientDistributionPackager.PackMobileAsync(options, context.CancellationToken);
            await task.SucceedAsync(
                $"Emitted {options.Platform.ToToken()} mobile release bundle in {options.ResolveOutputDir()}.",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageReleaseStepName, async context =>
        {
            var options = BindOptions(builder);
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging IntoChat OS client release ({options.Platform.ToToken()} v{options.Stamp.Version})",
                context.CancellationToken);

            if (options.Platform.IsDesktop())
            {
                _ = await OsBundleStage.StageAsync(options, context.CancellationToken);
                await ClientDistributionPackager.PackDesktopAsync(options, context.CancellationToken);
            }
            else
            {
                await ClientDistributionPackager.PackMobileAsync(options, context.CancellationToken);
            }

            await task.SucceedAsync(
                $"Packaged {options.Platform.ToToken()} v{options.Stamp.Version} into {options.ResolveOutputDir()}.",
                context.CancellationToken);
        });

        builder.Pipeline.AddStep(PackageOsStepName, async context =>
        {
            var options = BindOptions(builder);
            var arch = options.Platform == ClientPlatform.SovereignArm64 ? "arm64" : "x86_64";
            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Packaging Sovereign OS 3-Mode GPT .img.zst + Hybrid .iso ({arch} v{options.Stamp.Version})",
                context.CancellationToken);

            var artifacts = SovereignOsImagePackager.PackageDeterministicOsRelease(
                options.RepoRoot,
                options.ResolveOutputDir(),
                architecture: arch,
                version: options.Stamp.Version);

            await task.SucceedAsync(
                $"Emitted {Path.GetFileName(artifacts.DiskImageZstPath)}, {Path.GetFileName(artifacts.HybridIsoPath)}, and signed dm-verity manifest ({artifacts.Manifest.DmVerityRootHash[..12]}…).",
                context.CancellationToken);
        });

        return builder;
    }

    internal static DistributionOptions BindOptions(IDistributedApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        var platformRaw = cfg["Release:Platform"] ?? cfg["Release:Rid"];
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
            Stamp = stamp,
            AzureSigningEndpoint = cfg["Release:AzureSigningEndpoint"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ENDPOINT"),
            AzureSigningAccount = cfg["Release:AzureSigningAccount"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ACCOUNT"),
            AzureSigningProfile = cfg["Release:AzureSigningProfile"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_PROFILE"),
        };
    }
}
