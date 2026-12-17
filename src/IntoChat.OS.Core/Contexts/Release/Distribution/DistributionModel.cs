using System.Runtime.InteropServices;

namespace IntoChat.OS.Release.Distribution;

/// <summary>
/// Supported client distribution targets across Desktop (Velopack + composite OS bundle) and Mobile (Flutter remote UI).
/// </summary>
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

/// <summary>
/// Version-independent target descriptor for building and staging client bundles.
/// </summary>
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

    public static string VelopackChannel(this ClientPlatform platform)
    {
        if (platform.IsWindowsDesktop()) { return "win"; }
        if (platform.IsLinuxDesktop()) { return "linux"; }
        if (platform.IsMacOsDesktop()) { return "osx"; }
        throw new InvalidOperationException($"Platform '{platform}' is not a Velopack desktop target.");
    }

    public static string FlutterExecutableName(this ClientPlatform platform)
        => platform.IsWindowsDesktop() ? $"{FlutterDesktopBinaryBaseName}.exe" : FlutterDesktopBinaryBaseName;

    public static string KernelExecutableName(this ClientPlatform platform)
        => platform.IsWindowsDesktop() ? "IntoChat.OS.Kernel.exe" : "IntoChat.OS.Kernel";

    public static string MainExecutableName(this ClientPlatform platform)
        => platform.IsMacOsDesktop() ? FlutterDesktopBinaryBaseName : platform.KernelExecutableName();
}

/// <summary>
/// Semantic release stamp applied ONLY at the final distribution edge — never during OS bundle compilation.
/// </summary>
public sealed record ReleaseStamp
{
    public string Version { get; }
    public string Channel { get; }
    public string PublicDomain { get; }

    public ReleaseStamp(string? version, string? channel = null, string? publicDomain = null)
    {
        var normalized = string.IsNullOrWhiteSpace(version) ? "0.0.0-local" : version.Trim().TrimStart('v', 'V');
        if (!IsValidSemVer(normalized))
        {
            throw new ArgumentException($"Invalid SemVer 2.0 release version '{version}'.", nameof(version));
        }

        Version = normalized;
        Channel = string.IsNullOrWhiteSpace(channel) ? "stable" : channel.Trim();
        PublicDomain = string.IsNullOrWhiteSpace(publicDomain) ? ClientPlatformTargets.DefaultPublicDomain : publicDomain.Trim();
    }

    private static bool IsValidSemVer(string value)
    {
        var core = value.Split(['-', '+'], 2)[0];
        var parts = core.Split('.');
        return parts.Length == 3
            && parts.All(static p => p.Length > 0 && p.All(char.IsAsciiDigit));
    }
}

/// <summary>
/// Versionless filesystem layout of a staged desktop OS composite bundle.
/// On macOS, stages a canonical <c>IntoChat OS.app</c> bundle (<c>Contents/MacOS</c> + <c>Contents/Resources/runtime/{os,unithost,bin}</c> + <c>Contents/Resources/cli/intochat</c>).
/// On Windows and Linux, stages a flat Velopack pack root with a real root executable alongside <c>os/</c>, <c>unithost/</c>, <c>runtime/bin/</c>, and <c>shell/</c>.
/// </summary>
public sealed record OsBundleLayout(string RootDir, ClientPlatform Platform)
{
    public bool IsMacAppBundle => Platform.IsMacOsDesktop();

    public string MacAppBundleDir => Path.Combine(RootDir, ClientPlatformTargets.MacAppBundleFolderName);

    public string MacContentsDir => Path.Combine(MacAppBundleDir, "Contents");

    public string MacOsExecutablesDir => Path.Combine(MacContentsDir, "MacOS");

    public string MacResourcesDir => Path.Combine(MacContentsDir, "Resources");

    public string VelopackPackDir => IsMacAppBundle ? MacAppBundleDir : RootDir;

    public string KernelDir => IsMacAppBundle
        ? Path.Combine(MacResourcesDir, "runtime", "os")
        : Path.Combine(RootDir, "os");

    public string UnitHostDir => IsMacAppBundle
        ? Path.Combine(MacResourcesDir, "runtime", "unithost")
        : Path.Combine(RootDir, "unithost");

    public string RuntimeBinDir => IsMacAppBundle
        ? Path.Combine(MacResourcesDir, "runtime", "bin")
        : Path.Combine(RootDir, "runtime", "bin");

    public string CliDir => IsMacAppBundle
        ? Path.Combine(MacResourcesDir, "cli")
        : RootDir;

    public string ShellDir => IsMacAppBundle
        ? MacAppBundleDir
        : Path.Combine(RootDir, "shell");
}

/// <summary>
/// Configuration bound from <c>Release:*</c> or CLI flags for Aspire distribution pipeline steps.
/// </summary>
public sealed record DistributionOptions
{
    public required string RepoRoot { get; init; }
    public required ClientPlatform Platform { get; init; }
    public string Configuration { get; init; } = "Release";
    public bool SkipFlutter { get; init; }
    public string? BundleDir { get; init; }
    public string? OutputDir { get; init; }
    public string? Profile { get; init; }
    public ReleaseStamp Stamp { get; init; } = new(null);
    public string? AzureSigningEndpoint { get; init; }
    public string? AzureSigningAccount { get; init; }
    public string? AzureSigningProfile { get; init; }
    public string? SignAppIdentity { get; init; }
    public string? SignInstallIdentity { get; init; }
    public string? EntitlementsPath { get; init; }
    public string? NotaryProfile { get; init; }
    public string? Commit { get; init; }
    public string? OsImage { get; init; }
    public string? SandboxImage { get; init; }
    public string? DevBoxImage { get; init; }
    public string? DevSlotImage { get; init; }

    public bool HasAzureTrustedSigning =>
        !string.IsNullOrWhiteSpace(AzureSigningEndpoint)
        && !string.IsNullOrWhiteSpace(AzureSigningAccount)
        && !string.IsNullOrWhiteSpace(AzureSigningProfile);

    public string? EffectiveSignAppIdentity
        => FirstNonEmpty(SignAppIdentity, Environment.GetEnvironmentVariable("APPLE_SIGN_APP_IDENTITY"));

    public string? EffectiveSignInstallIdentity
        => FirstNonEmpty(SignInstallIdentity, Environment.GetEnvironmentVariable("APPLE_SIGN_INSTALL_IDENTITY"));

    public string? EffectiveEntitlementsPath
        => FirstNonEmpty(EntitlementsPath, Environment.GetEnvironmentVariable("APPLE_SIGN_ENTITLEMENTS_PATH"));

    public string? EffectiveNotaryProfile
        => FirstNonEmpty(NotaryProfile, Environment.GetEnvironmentVariable("APPLE_NOTARY_PROFILE"));

    public string ResolveBundleDir()
        => !string.IsNullOrWhiteSpace(BundleDir)
            ? Path.GetFullPath(BundleDir)
            : Path.Combine(RepoRoot, "artifacts", "bundle", Platform.ToToken());

    public string ResolveOutputDir()
        => !string.IsNullOrWhiteSpace(OutputDir)
            ? Path.GetFullPath(OutputDir)
            : Path.Combine(RepoRoot, "artifacts", "release");

    public string ResolveReleaseManifestPath() => Path.Combine(ResolveOutputDir(), "release-manifest.json");

    public static string FindRepoRoot(string? startDir = null)
    {
        foreach (var candidate in new[] { startDir, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(candidate)) { continue; }
            for (var dir = new DirectoryInfo(candidate); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Intochat.OS.slnx")))
                {
                    return dir.FullName;
                }
            }
        }

        throw new InvalidOperationException("Could not locate Intochat.OS.slnx in parent directories.");
    }

    private static string? FirstNonEmpty(string? primary, string? fallback)
        => !string.IsNullOrWhiteSpace(primary)
            ? primary.Trim()
            : (!string.IsNullOrWhiteSpace(fallback) ? fallback.Trim() : null);
}
