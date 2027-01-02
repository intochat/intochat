using System.Runtime.InteropServices;
using IntoChat.Host.Execution;

namespace IntoChat.Release.Distribution;

// A null package version leaves the version to ui/pubspec.yaml, as a development build does.
public sealed class FlutterToolchain(string uiDirectory, string? packageVersion, string? flutterExecutable = null)
{
    private const string UiBaseEnvironmentVariable = "INTOCHATOS_UI_BASE";
    private readonly string _flutter = string.IsNullOrWhiteSpace(flutterExecutable) ? "flutter" : flutterExecutable;

    public async Task<string> BuildWindowsDesktopAsync(bool release, CancellationToken cancellationToken)
    {
        await RunBuildAsync(["build", "windows", ModeFlag(release)], cancellationToken).ConfigureAwait(false);
        return RequireDirectory(
            Path.Combine(uiDirectory, "build", "windows", "x64", "runner", release ? "Release" : "Debug"),
            "Flutter Windows desktop build");
    }

    public static string ResolveLinuxBundlePath(string uiDirectory, bool release, ClientPlatform? platform = null)
    {
        var arch = platform switch
        {
            ClientPlatform.LinuxArm64 => "arm64",
            ClientPlatform.LinuxX64 => "x64",
            _ => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64",
        };
        return Path.Combine(uiDirectory, "build", "linux", arch, release ? "release" : "debug", "bundle");
    }

    public async Task<string> BuildLinuxDesktopAsync(bool release, CancellationToken cancellationToken, ClientPlatform? platform = null)
    {
        await RunBuildAsync(["build", "linux", ModeFlag(release)], cancellationToken).ConfigureAwait(false);
        return RequireDirectory(
            ResolveLinuxBundlePath(uiDirectory, release, platform),
            "Flutter Linux desktop build");
    }

    public async Task<string> BuildMacOsDesktopAsync(bool release, CancellationToken cancellationToken)
    {
        await RunBuildAsync(["build", "macos", ModeFlag(release)], cancellationToken).ConfigureAwait(false);
        var productsDir = Path.Combine(uiDirectory, "build", "macos", "Build", "Products", release ? "Release" : "Debug");
        var brandedApp = Path.Combine(productsDir, "IntoChat.app");
        return RequireDirectory(
            Directory.Exists(brandedApp) ? brandedApp : Path.Combine(productsDir, "intochat_os_flutter.app"),
            "Flutter macOS desktop build");
    }

    public async Task<string> BuildAndroidApkAsync(bool release, string? uiBase, CancellationToken cancellationToken)
    {
        List<string> args = ["build", "apk", ModeFlag(release)];
        AppendUiBaseDefine(args, uiBase);
        await RunBuildAsync(args, cancellationToken).ConfigureAwait(false);
        return RequireFile(
            Path.Combine(uiDirectory, "build", "app", "outputs", "flutter-apk", $"app-{(release ? "release" : "debug")}.apk"),
            "Android APK");
    }

    public async Task<string> BuildAndroidAppBundleAsync(bool release, string? uiBase, CancellationToken cancellationToken)
    {
        List<string> args = ["build", "appbundle", ModeFlag(release)];
        AppendUiBaseDefine(args, uiBase);
        await RunBuildAsync(args, cancellationToken).ConfigureAwait(false);
        return RequireFile(
            Path.Combine(uiDirectory, "build", "app", "outputs", "bundle", release ? "release" : "debug", $"app-{(release ? "release" : "debug")}.aab"),
            "Android App Bundle");
    }

    public async Task<string> BuildIosAsync(
        bool release,
        bool codesign,
        string? uiBase,
        CancellationToken cancellationToken,
        string? exportOptionsPlist = null)
    {
        List<string> args = BuildIosArguments(release, codesign, uiBase, exportOptionsPlist);
        await RunBuildAsync(args, cancellationToken).ConfigureAwait(false);
        return release && codesign
            ? RequireDirectory(Path.Combine(uiDirectory, "build", "ios", "ipa"), "iOS signed IPA output")
            : RequireDirectory(Path.Combine(uiDirectory, "build", "ios", "iphoneos", "Runner.app"), "iOS Runner.app");
    }

    public static List<string> BuildIosArguments(
        bool release,
        bool codesign,
        string? uiBase,
        string? exportOptionsPlist = null)
    {
        List<string> args = ["build", release && codesign ? "ipa" : "ios", ModeFlag(release)];
        if (!codesign)
        {
            args.Add("--no-codesign");
        }
        else if (release && !string.IsNullOrWhiteSpace(exportOptionsPlist))
        {
            args.Add($"--export-options-plist={exportOptionsPlist.Trim()}");
        }

        AppendUiBaseDefine(args, uiBase);
        return args;
    }

    private Task RunBuildAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(_flutter, WithPackageVersion(arguments))
        {
            WorkingDirectory = uiDirectory,
            InheritConsole = true,
            CreateNoWindow = false,
        }, cancellationToken);

    private List<string> WithPackageVersion(IReadOnlyList<string> arguments)
    {
        if (string.IsNullOrWhiteSpace(packageVersion)) { return [.. arguments]; }

        // Apple allows three numbers only; Flutter would turn 1.2.3-rc.4 into 1.2.3.4.
        var isApple = arguments[1] is "macos" or "ios" or "ipa";
        return [.. arguments, $"--build-name={(isApple ? packageVersion.Split('-', '+')[0] : packageVersion)}"];
    }

    private static string ModeFlag(bool release) => release ? "--release" : "--debug";

    private static void AppendUiBaseDefine(List<string> args, string? uiBase)
    {
        if (!string.IsNullOrWhiteSpace(uiBase))
        {
            args.Add($"--dart-define={UiBaseEnvironmentVariable}={uiBase}");
        }
    }

    private static string RequireDirectory(string path, string description)
        => Directory.Exists(path) ? path : throw new InvalidOperationException($"{description} output directory not found at '{path}'.");

    private static string RequireFile(string path, string description)
        => File.Exists(path) ? path : throw new InvalidOperationException($"{description} output file not found at '{path}'.");
}
