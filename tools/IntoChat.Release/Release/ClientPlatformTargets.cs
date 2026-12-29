using System.Runtime.InteropServices;

namespace IntoChat.Release.Distribution;

public enum ClientPlatform
{
    WinX64,
    LinuxX64,
    OsxArm64,
    Android,
    Ios,
    SovereignX64,
    SovereignArm64,
    WinArm64,
    LinuxArm64,
    OsxX64,
}

public static class ClientPlatformTargets
{
    public const string PackId = "IntoChatOS";
    public const string MacBundleId = "io.intochat.os";
    public const string MacAppBundleFolderName = "IntoChat OS.app";
    public const string FlutterDesktopBinaryBaseName = "intochat_os_flutter";
    public const string AppTitle = "IntoChat OS";
    public const string AppAuthors = "IntoChat";
    public const string DefaultPublicDomain = "intochat.io";
    public const string GitHubRepoUrl = "https://github.com/intochat/intochat";

    public static ClientPlatform Parse(string? raw)
    {
        var token = string.IsNullOrWhiteSpace(raw) ? DefaultHostToken() : raw.Trim().ToLowerInvariant();
        return token switch
        {
            "win-x64" or "windows" => ClientPlatform.WinX64,
            "win-arm64" => ClientPlatform.WinArm64,
            "linux-x64" or "linux" => ClientPlatform.LinuxX64,
            "linux-arm64" => ClientPlatform.LinuxArm64,
            "osx-arm64" or "macos" => ClientPlatform.OsxArm64,
            "osx-x64" => ClientPlatform.OsxX64,
            "android" => ClientPlatform.Android,
            "ios" => ClientPlatform.Ios,
            "sovereign-x64" => ClientPlatform.SovereignX64,
            "sovereign-arm64" => ClientPlatform.SovereignArm64,
            _ => throw new ArgumentException($"Unsupported client platform '{raw}'. Expected one of: win-x64, win-arm64, linux-x64, linux-arm64, osx-arm64, osx-x64, android, ios, sovereign-x64, sovereign-arm64.", nameof(raw)),
        };
    }

    public static string DefaultHostToken()
    {
        if (OperatingSystem.IsWindows())
        {
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        }

        if (OperatingSystem.IsMacOS())
        {
            return RuntimeInformation.OSArchitecture == Architecture.X64 ? "osx-x64" : "osx-arm64";
        }

        return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
    }

    public static string ToToken(this ClientPlatform platform) => platform switch
    {
        ClientPlatform.WinX64 => "win-x64",
        ClientPlatform.WinArm64 => "win-arm64",
        ClientPlatform.LinuxX64 => "linux-x64",
        ClientPlatform.LinuxArm64 => "linux-arm64",
        ClientPlatform.OsxArm64 => "osx-arm64",
        ClientPlatform.OsxX64 => "osx-x64",
        ClientPlatform.Android => "android",
        ClientPlatform.Ios => "ios",
        ClientPlatform.SovereignX64 => "sovereign-x64",
        ClientPlatform.SovereignArm64 => "sovereign-arm64",
        _ => throw new ArgumentOutOfRangeException(nameof(platform)),
    };

    public static bool IsWindowsDesktop(this ClientPlatform platform)
        => platform is ClientPlatform.WinX64 or ClientPlatform.WinArm64;

    public static bool IsLinuxDesktop(this ClientPlatform platform)
        => platform is ClientPlatform.LinuxX64 or ClientPlatform.LinuxArm64;

    public static bool IsMacOsDesktop(this ClientPlatform platform)
        => platform is ClientPlatform.OsxArm64 or ClientPlatform.OsxX64;

    public static bool IsDesktop(this ClientPlatform platform)
        => platform.IsWindowsDesktop() || platform.IsLinuxDesktop() || platform.IsMacOsDesktop();

    public static bool IsSovereignOs(this ClientPlatform platform)
        => platform is ClientPlatform.SovereignX64 or ClientPlatform.SovereignArm64;

    public static string DotnetRuntimeIdentifier(this ClientPlatform platform) => platform switch
    {
        ClientPlatform.SovereignX64 => "linux-x64",
        ClientPlatform.SovereignArm64 => "linux-arm64",
        _ => platform.ToToken(),
    };

    public static string VelopackChannel(this ClientPlatform platform) => platform switch
    {
        ClientPlatform.WinX64 or ClientPlatform.WinArm64
        or ClientPlatform.LinuxX64 or ClientPlatform.LinuxArm64
        or ClientPlatform.OsxArm64 or ClientPlatform.OsxX64 => platform.ToToken(),
        _ => throw new InvalidOperationException($"Platform '{platform}' is not a Velopack desktop target."),
    };

    public static string OsLauncherExecutableName(this ClientPlatform platform)
        => platform.IsWindowsDesktop() ? "IntoChat.OS.exe" : "IntoChat.OS";

    public static string FlutterExecutableName(this ClientPlatform platform)
        => platform.IsWindowsDesktop() ? $"{FlutterDesktopBinaryBaseName}.exe" : FlutterDesktopBinaryBaseName;

    public static string KernelExecutableName(this ClientPlatform platform)
        => platform.IsWindowsDesktop() ? "IntoChat.Kernel.exe" : "IntoChat.Kernel";

    public static string MainExecutableName(this ClientPlatform platform)
        => platform.IsMacOsDesktop() ? FlutterDesktopBinaryBaseName : platform.KernelExecutableName();
}
