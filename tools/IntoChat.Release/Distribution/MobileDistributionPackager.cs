using System.IO.Compression;

namespace IntoChat.Release.Distribution;

public static class MobileDistributionPackager
{
    public static async Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);

        var uiDir = Path.Combine(options.RepoRoot, "ui");
        var outputDir = options.ResolveOutputDir();
        _ = Directory.CreateDirectory(outputDir);
        var toolchain = new FlutterToolchain(uiDir, options.Stamp.Version);
        var checksums = options.Platform switch
        {
            ClientPlatform.Android => await PackAndroidAsync(options, toolchain, uiDir, outputDir, cancellationToken).ConfigureAwait(false),
            ClientPlatform.Ios => await PackIosAsync(options, toolchain, uiDir, outputDir, cancellationToken).ConfigureAwait(false),
            _ => throw new InvalidOperationException($"'{options.Platform}' is not a mobile target."),
        };

        await DistributionAliases.WriteSha256SumsAsync(Path.Combine(outputDir, $"SHA256SUMS.{options.Platform.ToToken()}"), checksums, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<List<(string FileName, string Sha256)>> PackAndroidAsync(
        DistributionOptions options,
        FlutterToolchain toolchain,
        string uiDir,
        string outputDir,
        CancellationToken ct)
    {
        var hasReleaseKeystore = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ANDROID_KEYSTORE_PATH"));
        var builtApk = await ResolveAndroidApkAsync(options, toolchain, uiDir, hasReleaseKeystore, ct).ConfigureAwait(false);
        var version = options.Stamp.Version;
        var isUnsigned = builtApk.EndsWith("-unsigned.apk", StringComparison.OrdinalIgnoreCase);
        var suffix = isUnsigned ? "android-unsigned.apk" : "android.apk";
        var results = CopyDualArtifact(builtApk, outputDir, $"intochat-{suffix}", $"intochat-{version}-{suffix}");
        if (options.AndroidBuildAppBundle)
        {
            await AppendAndroidAppBundleIfPresentAsync(options, toolchain, uiDir, outputDir, version, results, ct).ConfigureAwait(false);
        }

        return results;
    }

    private static async Task<string> ResolveAndroidApkAsync(
        DistributionOptions options,
        FlutterToolchain toolchain,
        string uiDir,
        bool hasReleaseKeystore,
        CancellationToken ct)
    {
        if (options.SkipFlutter)
        {
            var signed = Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", "app-release.apk");
            var unsigned = Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", "app-release-unsigned.apk");
            return File.Exists(signed) ? signed : RequireFile(unsigned, "Android release APK");
        }

        if (hasReleaseKeystore)
        {
            return await toolchain.BuildAndroidApkAsync(release: true, uiBase: options.MobileUiBase, ct).ConfigureAwait(false);
        }

        var unsignedPath = Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", "app-release-unsigned.apk");
        try
        {
            return await toolchain.BuildAndroidApkAsync(release: true, uiBase: options.MobileUiBase, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (File.Exists(unsignedPath))
        {
            return unsignedPath;
        }
    }

    private static async Task AppendAndroidAppBundleIfPresentAsync(
        DistributionOptions options,
        FlutterToolchain toolchain,
        string uiDir,
        string outputDir,
        string version,
        List<(string FileName, string Sha256)> results,
        CancellationToken ct)
    {
        var prebuiltAab = Path.Combine(uiDir, "build", "app", "outputs", "bundle", "release", "app-release.aab");
        var builtAab = options.SkipFlutter
            ? (File.Exists(prebuiltAab) ? prebuiltAab : null)
            : await toolchain.BuildAndroidAppBundleAsync(release: true, uiBase: options.MobileUiBase, ct).ConfigureAwait(false);
        if (builtAab is not null)
        {
            results.AddRange(CopyDualArtifact(builtAab, outputDir, "intochat-android.aab", $"intochat-{version}-android.aab"));
        }
    }

    private static List<(string FileName, string Sha256)> CopyDualArtifact(
        string sourcePath, string outputDir, string stableName, string versionedName)
    {
        var stable = DistributionAliases.CopyToOutput(sourcePath, outputDir, stableName);
        var versioned = DistributionAliases.CopyToOutput(sourcePath, outputDir, versionedName);
        return [(stableName, DistributionAliases.ComputeSha256(stable)), (versionedName, DistributionAliases.ComputeSha256(versioned))];
    }

    private static async Task<List<(string FileName, string Sha256)>> PackIosAsync(
        DistributionOptions options,
        FlutterToolchain toolchain,
        string uiDir,
        string outputDir,
        CancellationToken ct)
    {
        if (options.EffectiveIosCodesign)
        {
            return await PackSignedIosIpaAsync(options, toolchain, uiDir, outputDir, ct).ConfigureAwait(false);
        }

        var runnerApp = options.SkipFlutter
            ? Path.Combine(uiDir, "build", "ios", "iphoneos", "Runner.app")
            : await toolchain.BuildIosAsync(release: true, codesign: false, uiBase: options.MobileUiBase, ct).ConfigureAwait(false);
        if (!Directory.Exists(runnerApp)) { throw new InvalidOperationException($"iOS Runner.app not found at '{runnerApp}'."); }

        var ipaStage = Path.Combine(Path.GetTempPath(), $"intochat-ipa-{Guid.NewGuid():N}");
        try
        {
            var payloadDir = Path.Combine(ipaStage, "Payload");
            Directory.CreateDirectory(payloadDir);
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(runnerApp, Path.Combine(payloadDir, "Runner.app"));
            return await EmitIosIpaAsync(options.Stamp.Version, ipaStage, outputDir, ct).ConfigureAwait(false);
        }
        finally
        {
            if (Directory.Exists(ipaStage)) { Directory.Delete(ipaStage, recursive: true); }
        }
    }

    private static async Task<List<(string FileName, string Sha256)>> PackSignedIosIpaAsync(
        DistributionOptions options, FlutterToolchain toolchain, string uiDir, string outputDir, CancellationToken ct)
    {
        var ipaDir = options.SkipFlutter
            ? Path.Combine(uiDir, "build", "ios", "ipa")
            : await toolchain.BuildIosAsync(release: true, codesign: true, uiBase: options.MobileUiBase, ct, options.EffectiveIosExportOptionsPlist).ConfigureAwait(false);
        var builtIpa = Directory.Exists(ipaDir)
            ? Directory.EnumerateFiles(ipaDir, "*.ipa", SearchOption.TopDirectoryOnly).FirstOrDefault()
            : null;
        if (string.IsNullOrWhiteSpace(builtIpa))
        {
            throw new InvalidOperationException($"Signed iOS .ipa not found under '{ipaDir}'.");
        }

        return CopyDualArtifact(builtIpa, outputDir, "intochat-ios.ipa", $"intochat-{options.Stamp.Version}-ios.ipa");
    }

    private static async Task<List<(string FileName, string Sha256)>> EmitIosIpaAsync(string version, string ipaStage, string outputDir, CancellationToken ct)
    {
        var versionedIpaName = $"intochat-{version}-ios-unsigned.ipa";
        var versionedIpaPath = Path.Combine(outputDir, versionedIpaName);
        if (File.Exists(versionedIpaPath)) { File.Delete(versionedIpaPath); }
        if (!OperatingSystem.IsWindows()) { await CompanionArchiveExtractor.RunCheckedAsync("zip", ["-r", "-y", versionedIpaPath, "Payload"], ipaStage, ct).ConfigureAwait(false); }
        else { ZipFile.CreateFromDirectory(ipaStage, versionedIpaPath, CompressionLevel.Optimal, includeBaseDirectory: false); }

        var stableIpaPath = DistributionAliases.CopyToOutput(versionedIpaPath, outputDir, "intochat-ios-unsigned.ipa");
        return [(versionedIpaName, DistributionAliases.ComputeSha256(versionedIpaPath)), ("intochat-ios-unsigned.ipa", DistributionAliases.ComputeSha256(stableIpaPath))];
    }

    private static string RequireFile(string path, string description)
        => File.Exists(path) ? path : throw new InvalidOperationException($"{description} not found at '{path}'.");
}
