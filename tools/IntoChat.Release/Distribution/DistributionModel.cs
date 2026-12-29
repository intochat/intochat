namespace IntoChat.Release.Distribution;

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
        return parts.Length == 3 && parts.All(static p => p.Length > 0 && p.All(char.IsAsciiDigit));
    }
}

public sealed record OsBundleLayout(string RootDir, ClientPlatform Platform)
{
    public bool IsMacAppBundle => Platform.IsMacOsDesktop();
    public string MacAppBundleDir => Path.Combine(RootDir, ClientPlatformTargets.MacAppBundleFolderName);
    public string MacContentsDir => Path.Combine(MacAppBundleDir, "Contents");
    public string MacOsExecutablesDir => Path.Combine(MacContentsDir, "MacOS");
    public string MacResourcesDir => Path.Combine(MacContentsDir, "Resources");
    public string VelopackPackDir => IsMacAppBundle ? MacAppBundleDir : RootDir;
    public string KernelDir => IsMacAppBundle ? Path.Combine(MacResourcesDir, "runtime", "os") : Path.Combine(RootDir, "os");
    public string UnitHostDir => IsMacAppBundle ? Path.Combine(MacResourcesDir, "runtime", "unithost") : Path.Combine(RootDir, "unithost");
    public string RuntimeBinDir => IsMacAppBundle ? Path.Combine(MacResourcesDir, "runtime", "bin") : Path.Combine(RootDir, "runtime", "bin");
    public string CliDir => IsMacAppBundle ? Path.Combine(MacResourcesDir, "cli") : RootDir;
    public string ShellDir => IsMacAppBundle ? MacAppBundleDir : Path.Combine(RootDir, "shell");
}

public sealed record DistributionOptions
{
    public required string RepoRoot { get; init; }
    public required ClientPlatform Platform { get; init; }
    public string Configuration { get; init; } = "Release";
    public bool SkipFlutter { get; init; }
    public bool StrictBundle { get; init; }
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
    public bool? IosCodesign { get; init; }
    public string? IosExportOptionsPlist { get; init; }
    public bool AndroidBuildAppBundle { get; init; } = true;
    public string? MobileUiBase { get; init; }
    public string? Commit { get; init; }
    public string? OsImage { get; init; }
    public string? SandboxImage { get; init; }
    public string? DevBoxImage { get; init; }
    public string? DevSlotImage { get; init; }

    public bool HasAzureTrustedSigning =>
        !string.IsNullOrWhiteSpace(AzureSigningEndpoint)
        && !string.IsNullOrWhiteSpace(AzureSigningAccount)
        && !string.IsNullOrWhiteSpace(AzureSigningProfile);

    public string? EffectiveSignAppIdentity => FirstNonEmpty(SignAppIdentity, Environment.GetEnvironmentVariable("APPLE_SIGN_APP_IDENTITY"));
    public string? EffectiveSignInstallIdentity => FirstNonEmpty(SignInstallIdentity, Environment.GetEnvironmentVariable("APPLE_SIGN_INSTALL_IDENTITY"));
    public string? EffectiveEntitlementsPath => FirstNonEmpty(EntitlementsPath, Environment.GetEnvironmentVariable("APPLE_SIGN_ENTITLEMENTS_PATH"));
    public string? EffectiveNotaryProfile => FirstNonEmpty(NotaryProfile, Environment.GetEnvironmentVariable("APPLE_NOTARY_PROFILE"));
    public string? EffectiveIosExportOptionsPlist => FirstNonEmpty(IosExportOptionsPlist, Environment.GetEnvironmentVariable("APPLE_IOS_EXPORT_OPTIONS_PLIST"));
    public bool EffectiveIosCodesign => IosCodesign ?? !string.IsNullOrWhiteSpace(EffectiveIosExportOptionsPlist);

    public string ResolveBundleDir()
        => !string.IsNullOrWhiteSpace(BundleDir) ? Path.GetFullPath(BundleDir) : Path.Combine(RepoRoot, "artifacts", "bundle", Platform.ToToken());

    public string ResolveOutputDir()
        => !string.IsNullOrWhiteSpace(OutputDir) ? Path.GetFullPath(OutputDir) : Path.Combine(RepoRoot, "artifacts", "release");

    public string ResolveReleaseManifestPath() => Path.Combine(ResolveOutputDir(), "release-manifest.json");

    public static string FindRepoRoot(string? startDir = null)
    {
        foreach (var candidate in new[] { startDir, AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            if (string.IsNullOrWhiteSpace(candidate)) { continue; }
            for (var dir = new DirectoryInfo(candidate); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "IntoChat.slnx")))
                {
                    return dir.FullName;
                }
            }
        }

        throw new InvalidOperationException("Could not locate IntoChat.slnx in parent directories.");
    }

    private static string? FirstNonEmpty(string? primary, string? fallback)
        => !string.IsNullOrWhiteSpace(primary) ? primary.Trim() : (!string.IsNullOrWhiteSpace(fallback) ? fallback.Trim() : null);
}
