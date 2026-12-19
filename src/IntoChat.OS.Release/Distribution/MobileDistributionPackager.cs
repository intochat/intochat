using System.IO.Compression;

namespace IntoChat.OS.Release.Distribution;

public static class MobileDistributionPackager
{
    public static async Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);

        var uiDir = Path.Combine(options.RepoRoot, "ui");
        var outputDir = options.ResolveOutputDir();
        Directory.CreateDirectory(outputDir);
        var toolchain = new FlutterToolchain(uiDir);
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
        var builtApk = options.SkipFlutter
            ? RequireFile(Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", "app-release.apk"), "Android release APK")
            : await toolchain.BuildAndroidApkAsync(release: true, uiBase: null, ct).ConfigureAwait(false);

        var version = options.Stamp.Version;
        var stable = DistributionAliases.CopyToOutput(builtApk, outputDir, "intochat-android.apk");
        var versioned = DistributionAliases.CopyToOutput(builtApk, outputDir, $"intochat-{version}-android.apk");
        return
        [
            ("intochat-android.apk", DistributionAliases.ComputeSha256(stable)),
            ($"intochat-{version}-android.apk", DistributionAliases.ComputeSha256(versioned)),
        ];
    }

    private static async Task<List<(string FileName, string Sha256)>> PackIosAsync(DistributionOptions options, FlutterToolchain toolchain, string uiDir, string outputDir, CancellationToken ct)
    {
        var runnerApp = options.SkipFlutter ? Path.Combine(uiDir, "build", "ios", "iphoneos", "Runner.app") : await toolchain.BuildIosAsync(release: true, codesign: false, uiBase: null, ct).ConfigureAwait(false);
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
