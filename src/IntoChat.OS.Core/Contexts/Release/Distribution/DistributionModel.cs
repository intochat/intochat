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
}

/// <summary>
/// Version-independent target descriptor for building and staging client bundles.
/// </summary>
public static class ClientPlatformTargets
{
    public const string PackId = "IntoChatOS";
    public const string MacBundleId = "io.intochat.os";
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
            "linux-x64" or "linux" => ClientPlatform.LinuxX64,
            "osx-arm64" or "macos" => ClientPlatform.OsxArm64,
            "android" => ClientPlatform.Android,
            "ios" => ClientPlatform.Ios,
            "sovereign-x64" => ClientPlatform.SovereignX64,
            "sovereign-arm64" => ClientPlatform.SovereignArm64,
            _ => throw new ArgumentException($"Unsupported client platform '{raw}'. Expected one of: win-x64, linux-x64, osx-arm64, android, ios, sovereign-x64, sovereign-arm64.", nameof(raw)),
        };
    }

    public static string DefaultHostToken()
    {
        if (OperatingSystem.IsWindows()) { return "win-x64"; }
        if (OperatingSystem.IsMacOS()) { return "osx-arm64"; }
        return "linux-x64";
    }

    public static string ToToken(this ClientPlatform platform) => platform switch
    {
        ClientPlatform.WinX64 => "win-x64",
        ClientPlatform.LinuxX64 => "linux-x64",
        ClientPlatform.OsxArm64 => "osx-arm64",
        ClientPlatform.Android => "android",
        ClientPlatform.Ios => "ios",
        ClientPlatform.SovereignX64 => "sovereign-x64",
        ClientPlatform.SovereignArm64 => "sovereign-arm64",
        _ => throw new ArgumentOutOfRangeException(nameof(platform)),
    };

    public static bool IsDesktop(this ClientPlatform platform)
        => platform is ClientPlatform.WinX64 or ClientPlatform.LinuxX64 or ClientPlatform.OsxArm64;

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
        ClientPlatform.WinX64 => "win",
        ClientPlatform.LinuxX64 => "linux",
        ClientPlatform.OsxArm64 => "osx",
        _ => throw new InvalidOperationException($"Platform '{platform}' is not a Velopack desktop target."),
    };

    public static string MainExecutableName(this ClientPlatform platform)
        => platform == ClientPlatform.WinX64 ? "IntoChat.OS.Desktop.exe" : "IntoChat.OS.Desktop";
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
/// Versionless filesystem layout of a staged desktop OS composite bundle
/// (<c>Desktop</c> supervisor + <c>os/Kernel</c> + <c>unithost/Sandbox</c> + <c>shell/Flutter</c>).
/// </summary>
public sealed record OsBundleLayout(string RootDir, ClientPlatform Platform)
{
    public string KernelDir => Path.Combine(RootDir, "os");
    public string UnitHostDir => Path.Combine(RootDir, "unithost");
    public string ShellDir => Path.Combine(RootDir, "shell");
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
    public string? Commit { get; init; }
    public string? OsImage { get; init; }
    public string? SandboxImage { get; init; }
    public string? DevBoxImage { get; init; }
    public string? DevSlotImage { get; init; }

    public bool HasAzureTrustedSigning =>
        !string.IsNullOrWhiteSpace(AzureSigningEndpoint)
        && !string.IsNullOrWhiteSpace(AzureSigningAccount)
        && !string.IsNullOrWhiteSpace(AzureSigningProfile);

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
}
