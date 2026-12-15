using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Release.Distribution;

/// <summary>
/// Single strongly-typed Flutter CLI port shared across local developer pipelines (<c>aspire do build-*</c>)
/// and release distribution (<c>stage-os</c> / <c>package-mobile</c>).
/// </summary>
public sealed class FlutterToolchain(string uiDirectory, string? flutterExecutable = null)
{
    // Mirrors the AppHost's ShellNames.UIBaseEnvironmentVariable; the AppHost is above Core and cannot be referenced here.
    private const string UiBaseEnvironmentVariable = "INTOCHATOS_UI_BASE";

    private readonly string _flutter = string.IsNullOrWhiteSpace(flutterExecutable) ? "flutter" : flutterExecutable;

    public async Task<string> BuildWindowsDesktopAsync(bool release, CancellationToken cancellationToken)
    {
        await RunBuildAsync(["build", "windows", ModeFlag(release)], cancellationToken);
        return RequireDirectory(
            Path.Combine(uiDirectory, "build", "windows", "x64", "runner", release ? "Release" : "Debug"),
            "Flutter Windows desktop build");
    }

    public async Task<string> BuildLinuxDesktopAsync(bool release, CancellationToken cancellationToken)
    {
        await RunBuildAsync(["build", "linux", ModeFlag(release)], cancellationToken);
        return RequireDirectory(
            Path.Combine(uiDirectory, "build", "linux", "x64", release ? "release" : "debug", "bundle"),
            "Flutter Linux desktop build");
    }

    public async Task<string> BuildMacOsDesktopAsync(bool release, CancellationToken cancellationToken)
    {
        await RunBuildAsync(["build", "macos", ModeFlag(release)], cancellationToken);
        return RequireDirectory(
            Path.Combine(uiDirectory, "build", "macos", "Build", "Products", release ? "Release" : "Debug", "intochat_os_flutter.app"),
            "Flutter macOS desktop build");
    }

    public async Task<string> BuildAndroidApkAsync(bool release, string? uiBase, CancellationToken cancellationToken)
    {
        List<string> args = ["build", "apk", ModeFlag(release)];
        AppendUiBaseDefine(args, uiBase);
        await RunBuildAsync(args, cancellationToken);
        return RequireFile(
            Path.Combine(uiDirectory, "build", "app", "outputs", "flutter-apk", $"app-{(release ? "release" : "debug")}.apk"),
            "Android APK");
    }

    public async Task<string> BuildIosAsync(bool release, bool codesign, string? uiBase, CancellationToken cancellationToken)
    {
        List<string> args = ["build", release && codesign ? "ipa" : "ios", ModeFlag(release)];
        if (!codesign)
        {
            args.Add("--no-codesign");
        }

        AppendUiBaseDefine(args, uiBase);
        await RunBuildAsync(args, cancellationToken);
        return release && codesign
            ? RequireDirectory(Path.Combine(uiDirectory, "build", "ios", "ipa"), "iOS signed IPA output")
            : RequireDirectory(Path.Combine(uiDirectory, "build", "ios", "iphoneos", "Runner.app"), "iOS Runner.app");
    }

    private Task RunBuildAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        => HostProcess.RunCheckedAsync(new HostProcessRequest(_flutter, arguments)
        {
            WorkingDirectory = uiDirectory,
            InheritConsole = true,
            CreateNoWindow = false,
        }, cancellationToken);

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
