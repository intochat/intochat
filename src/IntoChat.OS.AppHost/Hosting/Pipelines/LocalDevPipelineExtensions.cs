#pragma warning disable ASPIREPIPELINES001
using Aspire.Hosting;
using Aspire.Hosting.Pipelines;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.LocalSetup;
using IntoChat.OS.Modules.Flutter.Aspire.Hosting;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Aspire.Hosting;

/// <summary>
/// Registers Aspire pipeline steps for local development maintenance (<c>preflight</c>, <c>openapi-check</c>, <c>reset</c>, <c>build-android</c>, <c>build-ios</c>, <c>build-macos</c>).
/// </summary>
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

        builder.Pipeline.AddStep(PreflightStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync("Running local IntoChat OS machine preflight checks", context.CancellationToken);
            var exitCode = await Preflight.RunAsync(["preflight"], Console.Out, context.CancellationToken);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Local preflight failed with exit code {exitCode}.");
            }
            await task.SucceedAsync("Machine passed IntoChat OS preflight.", context.CancellationToken);
        });

        builder.Pipeline.AddStep(OpenApiCheckStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync("Checking committed openapi/openapi.json against kernel build", context.CancellationToken);
            var repoRoot = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "..", ".."));
            var script = Path.Combine(repoRoot, "eng", "openapi.cs");
            var result = await HostProcess.RunAsync(
                new HostProcessRequest("dotnet", ["run", script]) { WorkingDirectory = repoRoot, InheritConsole = true, CreateNoWindow = false },
                context.CancellationToken);
            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException($"OpenAPI contract check failed with exit code {result.ExitCode}.");
            }
            await task.SucceedAsync("OpenAPI contract is up to date.", context.CancellationToken);
        });

        builder.Pipeline.AddStep(ResetStepName, async context =>
        {
            await using var task = await context.ReportingStep.CreateTaskAsync("Resetting local IntoChat OS checkout state", context.CancellationToken);
            var exitCode = await LocalReset.RunFromAppHostAsync(builder, ["--yes"]);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Local reset failed with exit code {exitCode}.");
            }
            await task.SucceedAsync("Local checkout state reset.", context.CancellationToken);
        });

        builder.Pipeline.AddStep(BuildAndroidStepName, async context =>
        {
            var flutterOptions = FlutterHostOptions.Overlay(new FlutterHostOptions(), builder.Configuration);
            var isRelease = builder.Configuration.GetValue<bool>("Android:Release") || flutterOptions.ReleaseBuild;
            var mode = isRelease ? "release" : "debug";
            var uiDir = ShellHostingExtensions.ResolveFlutterWorkingDirectory(builder.AppHostDirectory, flutterOptions.WorkingDirectory);
            var flutterCommand = FlutterHostLaunch.ResolveFlutterCommand(flutterOptions, builder.Configuration);

            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Building IntoChat Flutter Android APK ({mode})",
                context.CancellationToken);

            List<string> arguments = ["build", "apk", isRelease ? "--release" : "--debug"];

            var uiBase = builder.Configuration["Android:UiBase"];
            if (!string.IsNullOrWhiteSpace(uiBase))
            {
                arguments.Add($"--dart-define={ShellNames.UIBaseEnvironmentVariable}={uiBase}");
            }

            var exitCode = await RunFlutterAsync(flutterCommand, arguments, uiDir, context.CancellationToken);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Flutter Android APK build failed with exit code {exitCode}.");
            }

            var apkPath = Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", $"app-{mode}.apk");
            await task.SucceedAsync($"Built Android APK: {apkPath}", context.CancellationToken);
        });

        builder.Pipeline.AddStep(BuildIosStepName, async context =>
        {
            if (!OperatingSystem.IsMacOS())
            {
                throw new InvalidOperationException(
                    "Building the iOS app requires macOS with Xcode installed. " +
                    "Run 'aspire do build-ios' on macOS or a macOS CI runner.");
            }

            var flutterOptions = FlutterHostOptions.Overlay(new FlutterHostOptions(), builder.Configuration);
            var isRelease = builder.Configuration.GetValue<bool>("Ios:Release") || flutterOptions.ReleaseBuild;
            var codesign = builder.Configuration.GetValue<bool>("Ios:Codesign");
            var mode = isRelease ? "release" : "debug";
            var uiDir = ShellHostingExtensions.ResolveFlutterWorkingDirectory(builder.AppHostDirectory, flutterOptions.WorkingDirectory);
            var flutterCommand = FlutterHostLaunch.ResolveFlutterCommand(flutterOptions, builder.Configuration);

            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Building IntoChat Flutter iOS app ({mode}{(codesign ? ", signed" : ", no-codesign")})",
                context.CancellationToken);

            List<string> arguments = ["build", isRelease && codesign ? "ipa" : "ios", isRelease ? "--release" : "--debug"];
            if (!codesign)
            {
                arguments.Add("--no-codesign");
            }

            var uiBase = builder.Configuration["Ios:UiBase"] ?? flutterOptions.IosUiBase;
            if (!string.IsNullOrWhiteSpace(uiBase))
            {
                arguments.Add($"--dart-define={ShellNames.UIBaseEnvironmentVariable}={uiBase}");
            }

            var exitCode = await RunFlutterAsync(flutterCommand, arguments, uiDir, context.CancellationToken);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Flutter iOS build failed with exit code {exitCode}.");
            }

            var artifactPath = isRelease && codesign
                ? Path.Combine(uiDir, "build", "ios", "ipa")
                : Path.Combine(uiDir, "build", "ios", "iphoneos", "Runner.app");
            await task.SucceedAsync($"Built iOS artifact: {artifactPath}", context.CancellationToken);
        });

        builder.Pipeline.AddStep(BuildMacOsStepName, async context =>
        {
            if (!OperatingSystem.IsMacOS())
            {
                throw new InvalidOperationException(
                    "Building the macOS app requires macOS with Xcode installed. " +
                    "Run 'aspire do build-macos' on macOS or a macOS CI runner.");
            }

            var flutterOptions = FlutterHostOptions.Overlay(new FlutterHostOptions(), builder.Configuration);
            var isRelease = builder.Configuration.GetValue<bool>("MacOs:Release") || flutterOptions.ReleaseBuild;
            var mode = isRelease ? "release" : "debug";
            var uiDir = ShellHostingExtensions.ResolveFlutterWorkingDirectory(builder.AppHostDirectory, flutterOptions.WorkingDirectory);
            var flutterCommand = FlutterHostLaunch.ResolveFlutterCommand(flutterOptions, builder.Configuration);

            await using var task = await context.ReportingStep.CreateTaskAsync(
                $"Building IntoChat Flutter macOS app ({mode})",
                context.CancellationToken);

            List<string> arguments = ["build", "macos", isRelease ? "--release" : "--debug"];

            var exitCode = await RunFlutterAsync(flutterCommand, arguments, uiDir, context.CancellationToken);
            if (exitCode != 0)
            {
                throw new InvalidOperationException($"Flutter macOS build failed with exit code {exitCode}.");
            }

            var folder = isRelease ? "Release" : "Debug";
            var appPath = Path.Combine(uiDir, "build", "macos", "Build", "Products", folder, "intochat_os_flutter.app");
            await task.SucceedAsync($"Built macOS app: {appPath}", context.CancellationToken);
        });

        return builder;
    }

    // The developer watches the build on this console.
    private static async Task<int> RunFlutterAsync(string flutterCommand, List<string> arguments, string uiDir, CancellationToken cancellationToken)
        => (await HostProcess.RunAsync(
            new HostProcessRequest(flutterCommand, arguments) { WorkingDirectory = uiDir, InheritConsole = true, CreateNoWindow = false },
            cancellationToken)).ExitCode;
}
