using IntoChat.Host.Execution;

namespace IntoChat.Release.Distribution;

public static partial class DesktopDistributionPackager
{
    private static async Task EmitAdditionalPlatformInstallersAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        CancellationToken ct)
    {
        if (options.Platform.IsWindowsDesktop() && OperatingSystem.IsWindows())
        {
            await MsixDistributionPackager.TryBuildMsixAsync(options, bundleDir, outputDir, ct).ConfigureAwait(false);
        }
        else if (options.Platform.IsLinuxDesktop() && OperatingSystem.IsLinux())
        {
            await TryBuildLinuxDebAsync(options, bundleDir, outputDir, ct).ConfigureAwait(false);
        }
        else if (options.Platform.IsMacOsDesktop() && OperatingSystem.IsMacOS())
        {
            await TryNotarizeMacInstallersAsync(options, outputDir, ct).ConfigureAwait(false);
        }
    }

    private static async Task TryBuildLinuxDebAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        CancellationToken ct)
    {
        var script = Path.Combine(options.RepoRoot, "eng", "release", "linux", "build-deb.sh");
        if (!File.Exists(script) || !ExecutableLocator.TryResolve("dpkg-deb", out _)) { return; }

        var debArch = options.Platform == ClientPlatform.LinuxArm64 ? "arm64" : "amd64";
        await CompanionArchiveExtractor.RunCheckedAsync("bash", [script, bundleDir, outputDir, options.Stamp.Version, debArch], options.RepoRoot, ct).ConfigureAwait(false);
    }

    private static async Task SignMacAppInsideOutAsync(DistributionOptions options, string bundleDir, CancellationToken ct)
    {
        var identity = options.EffectiveSignAppIdentity;
        if (string.IsNullOrWhiteSpace(identity)) { return; }

        var layout = new OsBundleLayout(bundleDir, options.Platform);
        if (!Directory.Exists(layout.MacAppBundleDir)) { return; }

        var entitlements = options.EffectiveEntitlementsPath ?? Path.Combine(options.RepoRoot, "ui", "macos", "Runner", "Release.entitlements");
        await SignDirectoryExecutablesAsync(layout.MacResourcesDir, identity, entitlements, options.RepoRoot, ct).ConfigureAwait(false);
        await SignDirectoryExecutablesAsync(Path.Combine(layout.MacContentsDir, "Frameworks"), identity, entitlements, options.RepoRoot, ct).ConfigureAwait(false);
        await SignDirectoryExecutablesAsync(layout.MacOsExecutablesDir, identity, entitlements, options.RepoRoot, ct).ConfigureAwait(false);
        await RunCodesignAsync(layout.MacAppBundleDir, identity, entitlements, options.RepoRoot, ct).ConfigureAwait(false);
    }

    private static async Task SignDirectoryExecutablesAsync(
        string rootDir,
        string identity,
        string entitlements,
        string repoRoot,
        CancellationToken ct)
    {
        if (!Directory.Exists(rootDir)) { return; }
        foreach (var file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
        {
            if (file.EndsWith(".dylib", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(file).Length == 0)
            {
                await RunCodesignAsync(file, identity, entitlements, repoRoot, ct).ConfigureAwait(false);
            }
        }
    }

    private static Task RunCodesignAsync(string targetPath, string identity, string entitlements, string repoRoot, CancellationToken ct)
    {
        List<string> args = ["codesign", "--force", "--options", "runtime", "--timestamp", "--sign", identity];
        if (File.Exists(entitlements)) { args.AddRange(["--entitlements", entitlements]); }
        args.Add(targetPath);
        return CompanionArchiveExtractor.RunCheckedAsync("xcrun", args, repoRoot, ct);
    }

    private static async Task TryNotarizeMacInstallersAsync(DistributionOptions options, string outputDir, CancellationToken ct)
    {
        var profile = options.EffectiveNotaryProfile;
        var installIdentity = options.EffectiveSignInstallIdentity;

        foreach (var pkg in Directory.GetFiles(outputDir, "*.pkg"))
        {
            if (!string.IsNullOrWhiteSpace(installIdentity))
            {
                var signedPkg = $"{pkg}.signed";
                await CompanionArchiveExtractor.RunCheckedAsync("productsign", ["--sign", installIdentity, "--timestamp", pkg, signedPkg], options.RepoRoot, ct).ConfigureAwait(false);
                File.Move(signedPkg, pkg, overwrite: true);
            }

            if (!string.IsNullOrWhiteSpace(profile))
            {
                await CompanionArchiveExtractor.RunCheckedAsync("xcrun", ["notarytool", "submit", pkg, "--keychain-profile", profile, "--wait"], options.RepoRoot, ct).ConfigureAwait(false);
                await CompanionArchiveExtractor.RunCheckedAsync("xcrun", ["stapler", "staple", pkg], options.RepoRoot, ct).ConfigureAwait(false);
            }
        }

        if (string.IsNullOrWhiteSpace(profile)) { return; }

        var dmg = Directory.GetFiles(outputDir, "*.dmg").FirstOrDefault();
        if (dmg is null) { return; }
        await CompanionArchiveExtractor.RunCheckedAsync("xcrun", ["notarytool", "submit", dmg, "--keychain-profile", profile, "--wait"], options.RepoRoot, ct).ConfigureAwait(false);
        await CompanionArchiveExtractor.RunCheckedAsync("xcrun", ["stapler", "staple", dmg], options.RepoRoot, ct).ConfigureAwait(false);
    }
}
