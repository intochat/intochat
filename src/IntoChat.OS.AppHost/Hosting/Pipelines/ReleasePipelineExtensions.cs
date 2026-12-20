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

public static class ReleasePipelineExtensions
{
    public const string StageOsStepName = "stage-os";
    public const string PackageDesktopStepName = "package-desktop";
    public const string PackageMobileStepName = "package-mobile";
    public const string PackageReleaseStepName = "package-release";
    public const string PackageDryRunStepName = "package-dry-run";
    public const string PackageOsStepName = SovereignOsImagePackager.PackageOsStepName;
    public const string VerifyReproducibleOsStepName = "verify-reproducible-os";
    public const string BootVmStepName = "boot-vm";

    private sealed record BootVmOptions(string Architecture, SovereignBootMode BootMode, string? GpuPassthroughBdf);

    public static IDistributedApplicationBuilder AddReleasePackagingPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddSingleton<ISovereignRelease, SovereignReleaseService>();
        builder.Pipeline.AddStep(PackageDryRunStepName, context => RunDryRunAsync(builder, context));
        builder.Pipeline.AddStep(StageOsStepName, context => RunStageOsAsync(builder, context));
        builder.Pipeline.AddStep(PackageDesktopStepName, context => RunPackDesktopAsync(builder, context), dependsOn: StageOsStepName);
        builder.Pipeline.AddStep(PackageMobileStepName, context => RunPackMobileAsync(builder, context));
        builder.Pipeline.AddStep(PackageReleaseStepName, context => RunPackReleaseAsync(builder, context));
        builder.Pipeline.AddStep(PackageOsStepName, context => RunPackageOsAsync(builder, context));
        builder.Pipeline.AddStep(VerifyReproducibleOsStepName, context => RunVerifyReproAsync(builder, context));
        builder.Pipeline.AddStep(BootVmStepName, context => RunBootVmAsync(builder, context));
        return builder;
    }

    internal static DistributionOptions BindOptions(IDistributedApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        return new DistributionOptions
        {
            RepoRoot = RepoRoot(builder),
            Platform = ClientPlatformTargets.Parse(ResolvePlatformToken(cfg)),
            Configuration = cfg["Release:Configuration"] is { Length: > 0 } buildCfg ? buildCfg : "Release",
            SkipFlutter = cfg.GetValue<bool>("Release:SkipFlutter"),
            BundleDir = cfg["Release:BundleDir"],
            OutputDir = cfg["Release:OutputDir"],
            Profile = cfg["Release:Profile"],
            Stamp = new ReleaseStamp(cfg["Release:Version"] ?? Environment.GetEnvironmentVariable("INTOCHAT_VERSION"), cfg["Release:Channel"] ?? Environment.GetEnvironmentVariable("INTOCHAT_CHANNEL"), cfg["Release:PublicDomain"] ?? Environment.GetEnvironmentVariable("INTOCHAT_PUBLIC_DOMAIN")),
            Commit = cfg["Release:Commit"] ?? Environment.GetEnvironmentVariable("GITHUB_SHA"),
            OsImage = cfg["Release:OsImage"],
            SandboxImage = cfg["Release:SandboxImage"],
            DevBoxImage = cfg["Release:DevBoxImage"],
            DevSlotImage = cfg["Release:DevSlotImage"],
            AzureSigningEndpoint = cfg["Release:AzureSigningEndpoint"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ENDPOINT"),
            AzureSigningAccount = cfg["Release:AzureSigningAccount"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_ACCOUNT"),
            AzureSigningProfile = cfg["Release:AzureSigningProfile"] ?? Environment.GetEnvironmentVariable("AZURE_ARTIFACT_SIGNING_PROFILE"),
            SignAppIdentity = cfg["Release:SignAppIdentity"] ?? Environment.GetEnvironmentVariable("APPLE_SIGN_APP_IDENTITY"),
            SignInstallIdentity = cfg["Release:SignInstallIdentity"] ?? Environment.GetEnvironmentVariable("APPLE_SIGN_INSTALL_IDENTITY"),
            EntitlementsPath = cfg["Release:EntitlementsPath"] ?? Environment.GetEnvironmentVariable("APPLE_SIGN_ENTITLEMENTS_PATH"),
            NotaryProfile = cfg["Release:NotaryProfile"] ?? Environment.GetEnvironmentVariable("APPLE_NOTARY_PROFILE"),
            IosCodesign = cfg.GetValue<bool?>("Release:IosCodesign"),
            IosExportOptionsPlist = cfg["Release:IosExportOptionsPlist"] ?? Environment.GetEnvironmentVariable("APPLE_IOS_EXPORT_OPTIONS_PLIST"),
            AndroidBuildAppBundle = cfg.GetValue("Release:AndroidBuildAppBundle", true),
            MobileUiBase = cfg["Release:MobileUiBase"] ?? Environment.GetEnvironmentVariable("INTOCHATOS_MOBILE_UI_BASE"),
        };
    }

    private static string? ResolvePlatformToken(IConfiguration cfg)
    {
        var platformRaw = cfg["Release:Platform"] ?? cfg["Release:Rid"];
        if (string.IsNullOrWhiteSpace(platformRaw) && cfg["Release:Architecture"] is { Length: > 0 } archRaw)
        {
            platformRaw = SovereignReleaseService.NormalizeArchitecture(archRaw) == "arm64" ? "sovereign-arm64" : "sovereign-x64";
        }

        return platformRaw;
    }

    private static async Task RunDryRunAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Validating packaging inputs for {options.Platform.ToToken()}", context.CancellationToken);
        var verified = await context.Services.GetRequiredService<ISovereignRelease>().AssertPackagingInputsAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Verified {verified.Length} packaging inputs for {options.Platform.ToToken()} (output: {options.ResolveOutputDir()}).", context.CancellationToken);
    }

    private static async Task RunStageOsAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Staging versionless IntoChat OS desktop bundle ({options.Platform.ToToken()})", context.CancellationToken);
        var layout = await context.Services.GetRequiredService<ISovereignRelease>().StageOsBundleAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Staged composite OS bundle at {layout.RootDir}.", context.CancellationToken);
    }

    private static async Task RunPackDesktopAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging {options.Platform.ToToken()} v{options.Stamp.Version} via Velopack", context.CancellationToken);
        await context.Services.GetRequiredService<ISovereignRelease>().PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Emitted Velopack installers, delta update feed, and release archives in {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static async Task RunPackMobileAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging Flutter mobile client ({options.Platform.ToToken()} v{options.Stamp.Version})", context.CancellationToken);
        await context.Services.GetRequiredService<ISovereignRelease>().PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Emitted {options.Platform.ToToken()} mobile release bundle in {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static async Task RunPackReleaseAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        var release = context.Services.GetRequiredService<ISovereignRelease>();
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging IntoChat OS client release ({options.Platform.ToToken()} v{options.Stamp.Version})", context.CancellationToken);
        if (options.Platform.IsDesktop())
        {
            _ = await release.StageOsBundleAsync(options, context.CancellationToken).ConfigureAwait(false);
            await release.PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
        }
        else
        {
            await release.PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
        }

        await task.SucceedAsync($"Packaged {options.Platform.ToToken()} v{options.Stamp.Version} into {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static async Task RunPackageOsAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        var arch = options.Platform == ClientPlatform.SovereignArm64 ? "arm64" : "x86_64";
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging Sovereign OS 3-Mode GPT .img.zst + Hybrid .iso ({arch} v{options.Stamp.Version})", context.CancellationToken);
        var artifacts = await context.Services.GetRequiredService<ISovereignRelease>().PackageOsAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Emitted {Path.GetFileName(artifacts.DiskImageZstPath)}, {Path.GetFileName(artifacts.HybridIsoPath)}, and signed dm-verity manifest ({artifacts.Manifest.DmVerityRootHash[..12]}…).", context.CancellationToken);
    }

    private static async Task RunVerifyReproAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync("Verifying bit-for-bit EROFS, initramfs, and dm-verity root reproducibility", context.CancellationToken);
        var requireAll = builder.Configuration.GetValue<bool>("Release:RequireAllInvariants");
        var receipt = SovereignReproducibilityVerifier.VerifyAndEmitReceipt(RepoRoot(builder), requireAllInvariants: requireAll);
        if (!receipt.BitForBitReproducible)
        {
            throw new InvalidOperationException($"Reproducibility gate failed for dm-verity root '{receipt.DmVerityRootHash}'.");
        }

        await task.SucceedAsync($"Reproducible EROFS & dm-verity root: {receipt.DmVerityRootHash} (allPassed={receipt.AllPassed})", context.CancellationToken);
    }

    private static async Task RunBootVmAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var spec = ParseBootVmOptions(builder.Configuration);
        var release = context.Services.GetRequiredService<ISovereignRelease>();
        await using var task = await context.ReportingStep.CreateTaskAsync($"Preparing Sovereign OS QEMU preview ({spec.Architecture}, mode={spec.BootMode})", context.CancellationToken);
        var prepared = await release.PrepareBootVmAsync(RepoRoot(builder), spec.BootMode, spec.Architecture, spec.GpuPassthroughBdf, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync(string.Join(' ', release.PreviewBootVmArguments(prepared)), context.CancellationToken);
    }

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));

    private static BootVmOptions ParseBootVmOptions(IConfiguration config)
    {
        var mode = config["Release:BootMode"] is { Length: > 0 } rawMode && SovereignBootModes.TryParse(rawMode, out var parsed)
            ? parsed
            : SovereignBootMode.Ephemeral;
        return new BootVmOptions(SovereignReleaseService.NormalizeArchitecture(config["Release:Architecture"] ?? config["Release:Platform"] ?? "x86_64"), mode, config["Release:GpuPassthroughBdf"]);
    }
}
