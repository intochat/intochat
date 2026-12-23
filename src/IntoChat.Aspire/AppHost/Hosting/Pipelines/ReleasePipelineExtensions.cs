using Aspire.Hosting.Pipelines;
using IntoChat.Release.Distribution;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Hosting;

public static class ReleasePipelineExtensions
{
    public const string StageOsStepName = "stage-os";
    public const string PackageDesktopStepName = "package-desktop";
    public const string PackageMobileStepName = "package-mobile";
    public const string PackageReleaseStepName = "package-release";
    public const string PackageDryRunStepName = "package-dry-run";

    public static IDistributedApplicationBuilder AddReleasePackagingPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Pipeline.AddStep(PackageDryRunStepName, context => RunDryRunAsync(builder, context));
        builder.Pipeline.AddStep(StageOsStepName, context => RunStageOsAsync(builder, context));
        builder.Pipeline.AddStep(PackageDesktopStepName, context => RunPackDesktopAsync(builder, context), dependsOn: StageOsStepName);
        builder.Pipeline.AddStep(PackageMobileStepName, context => RunPackMobileAsync(builder, context));
        builder.Pipeline.AddStep(PackageReleaseStepName, context => RunPackReleaseAsync(builder, context));
        return builder;
    }

    internal static DistributionOptions BindOptions(IDistributedApplicationBuilder builder)
    {
        var cfg = builder.Configuration;
        return new DistributionOptions
        {
            RepoRoot = RepoRoot(builder),
            Platform = ClientPlatformTargets.Parse(cfg["Release:Platform"] ?? cfg["Release:Rid"]),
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

    private static async Task RunDryRunAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Validating packaging inputs for {options.Platform.ToToken()}", context.CancellationToken);
        var verified = OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);
        await task.SucceedAsync($"Verified {verified.Length} packaging inputs for {options.Platform.ToToken()} (output: {options.ResolveOutputDir()}).", context.CancellationToken);
    }

    private static async Task RunStageOsAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Staging versionless IntoChat OS desktop bundle ({options.Platform.ToToken()})", context.CancellationToken);
        var layout = await OsBundleStage.StageAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Staged composite OS bundle at {layout.RootDir}.", context.CancellationToken);
    }

    private static async Task RunPackDesktopAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging {options.Platform.ToToken()} v{options.Stamp.Version} via Velopack", context.CancellationToken);
        await ClientDistributionPackager.PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Emitted Velopack installers, delta update feed, and release archives in {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static async Task RunPackMobileAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging Flutter mobile client ({options.Platform.ToToken()} v{options.Stamp.Version})", context.CancellationToken);
        await ClientDistributionPackager.PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
        await task.SucceedAsync($"Emitted {options.Platform.ToToken()} mobile release bundle in {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static async Task RunPackReleaseAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var options = BindOptions(builder);
        await using var task = await context.ReportingStep.CreateTaskAsync($"Packaging IntoChat OS client release ({options.Platform.ToToken()} v{options.Stamp.Version})", context.CancellationToken);
        if (options.Platform.IsDesktop())
        {
            _ = await OsBundleStage.StageAsync(options, context.CancellationToken).ConfigureAwait(false);
            await ClientDistributionPackager.PackDesktopAsync(options, context.CancellationToken).ConfigureAwait(false);
        }
        else
        {
            await ClientDistributionPackager.PackMobileAsync(options, context.CancellationToken).ConfigureAwait(false);
        }

        await task.SucceedAsync($"Packaged {options.Platform.ToToken()} v{options.Stamp.Version} into {options.ResolveOutputDir()}.", context.CancellationToken);
    }

    private static string RepoRoot(IDistributedApplicationBuilder builder)
        => Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
}
