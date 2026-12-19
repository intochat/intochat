using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.LocalSetup;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using IntoChat.OS.Release.Distribution;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

public static class LocalDevPipelineExtensions
{
    public const string PreflightStepName = "preflight";
    public const string OpenApiCheckStepName = "openapi-check";
    public const string ResetStepName = "reset";
    public const string BuildAndroidStepName = "build-android";
    public const string BuildIosStepName = "build-ios";
    public const string BuildMacOsStepName = "build-macos";

    public static IDistributedApplicationBuilder AddLocalDevPipeline(this IDistributedApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Pipeline.AddStep(PreflightStepName, RunPreflightAsync);
        builder.Pipeline.AddStep(OpenApiCheckStepName, context => RunOpenApiCheckAsync(builder, context));
        builder.Pipeline.AddStep(ResetStepName, context => RunResetAsync(builder, context));
        builder.Pipeline.AddStep(BuildAndroidStepName, context => BuildAndroidAsync(builder, context));
        builder.Pipeline.AddStep(BuildIosStepName, context => BuildIosAsync(builder, context));
        builder.Pipeline.AddStep(BuildMacOsStepName, context => BuildMacOsAsync(builder, context));
        return builder;
    }

    private static async Task RunPreflightAsync(PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync("Running local IntoChat OS machine preflight checks", context.CancellationToken);
        var exitCode = await Preflight.RunAsync(["preflight"], Console.Out, context.CancellationToken);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Local preflight failed with exit code {exitCode}.");
        }

        await task.SucceedAsync("Machine passed IntoChat OS preflight.", context.CancellationToken);
    }

    private static async Task RunOpenApiCheckAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync("Checking committed openapi/openapi.json against kernel build", context.CancellationToken);
        var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
        await HostProcess.RunCheckedAsync(
            new HostProcessRequest("dotnet", ["run", Path.Combine(repoRoot, "eng", "openapi.cs")]) { WorkingDirectory = repoRoot, InheritConsole = true, CreateNoWindow = false },
            context.CancellationToken);
        await task.SucceedAsync("OpenAPI contract is up to date.", context.CancellationToken);
    }

    private static async Task RunResetAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        await using var task = await context.ReportingStep.CreateTaskAsync("Resetting local IntoChat OS checkout state", context.CancellationToken);
        var exitCode = await LocalReset.RunFromAppHostAsync(builder, ["--yes"]);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"Local reset failed with exit code {exitCode}.");
        }

        await task.SucceedAsync("Local checkout state reset.", context.CancellationToken);
    }

    private static async Task BuildAndroidAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        var (toolchain, flutterOptions) = ResolveToolchain(builder);
        var isRelease = builder.Configuration.GetValue<bool>("Android:Release") || flutterOptions.ReleaseBuild;
        await using var task = await context.ReportingStep.CreateTaskAsync($"Building IntoChat Flutter Android APK ({(isRelease ? "release" : "debug")})", context.CancellationToken);
        var apkPath = await toolchain.BuildAndroidApkAsync(isRelease, builder.Configuration["Android:UiBase"], context.CancellationToken);
        await task.SucceedAsync($"Built Android APK: {apkPath}", context.CancellationToken);
    }

    private static async Task BuildIosAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        RequireMacOs("iOS app", "build-ios");
        var (toolchain, flutterOptions) = ResolveToolchain(builder);
        var isRelease = builder.Configuration.GetValue<bool>("Ios:Release") || flutterOptions.ReleaseBuild;
        var codesign = builder.Configuration.GetValue<bool>("Ios:Codesign");
        await using var task = await context.ReportingStep.CreateTaskAsync($"Building IntoChat Flutter iOS app ({(isRelease ? "release" : "debug")}{(codesign ? ", signed" : ", no-codesign")})", context.CancellationToken);
        var artifactPath = await toolchain.BuildIosAsync(isRelease, codesign, builder.Configuration["Ios:UiBase"] ?? flutterOptions.IosUiBase, context.CancellationToken);
        await task.SucceedAsync($"Built iOS artifact: {artifactPath}", context.CancellationToken);
    }

    private static async Task BuildMacOsAsync(IDistributedApplicationBuilder builder, PipelineStepContext context)
    {
        RequireMacOs("macOS app", "build-macos");
        var (toolchain, flutterOptions) = ResolveToolchain(builder);
        var isRelease = builder.Configuration.GetValue<bool>("MacOs:Release") || flutterOptions.ReleaseBuild;
        await using var task = await context.ReportingStep.CreateTaskAsync($"Building IntoChat Flutter macOS app ({(isRelease ? "release" : "debug")})", context.CancellationToken);
        var appPath = await toolchain.BuildMacOsDesktopAsync(isRelease, context.CancellationToken);
        await task.SucceedAsync($"Built macOS app: {appPath}", context.CancellationToken);
    }

    private static (FlutterToolchain Toolchain, FlutterHostOptions Options) ResolveToolchain(IDistributedApplicationBuilder builder)
    {
        var options = FlutterHostOptions.Overlay(new FlutterHostOptions(), builder.Configuration);
        var uiDir = ShellHostingExtensions.ResolveFlutterWorkingDirectory(builder.AppHostDirectory, options.WorkingDirectory);
        return (new FlutterToolchain(uiDir, FlutterHostLaunch.ResolveFlutterCommand(options, builder.Configuration)), options);
    }

    private static void RequireMacOs(string targetDescription, string stepName)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new InvalidOperationException($"Building the {targetDescription} requires macOS with Xcode installed. Run 'aspire do {stepName}' on macOS or a macOS CI runner.");
        }
    }
}
