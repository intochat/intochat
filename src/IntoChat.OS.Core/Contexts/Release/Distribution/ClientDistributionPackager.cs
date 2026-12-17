using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Release.Distribution;

/// <summary>
/// Packages a pre-staged versionless <see cref="OsBundleLayout"/> into cross-platform Velopack installers
/// and delta auto-update feeds (<c>Setup.exe</c>, <c>.pkg</c>/<c>.dmg</c>, <c>.AppImage</c>/<c>.deb</c>,
/// <c>releases.{channel}.json</c>, and <c>*-delta.nupkg</c>) or packages mobile Flutter clients (<c>.apk</c>/<c>.ipa</c>).
/// </summary>
public static class ClientDistributionPackager
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static async Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var bundleDir = options.ResolveBundleDir();
        if (!Directory.Exists(bundleDir))
        {
            throw new InvalidOperationException($"Staged desktop bundle directory '{bundleDir}' does not exist. Run 'stage-os' first.");
        }

        var outputDir = options.ResolveOutputDir();
        Directory.CreateDirectory(outputDir);

        var channel = options.Platform.VelopackChannel();
        await TryDownloadPriorVelopackFeedAsync(options.RepoRoot, outputDir, channel, cancellationToken);

        string? trustedSignMetadata = null;
        if (options.Platform.IsWindowsDesktop() && options.HasAzureTrustedSigning)
        {
            var metadata = new JsonObject
            {
                ["Endpoint"] = options.AzureSigningEndpoint,
                ["CodeSigningAccountName"] = options.AzureSigningAccount,
                ["CertificateProfileName"] = options.AzureSigningProfile,
            };
            trustedSignMetadata = Path.Combine(Path.GetTempPath(), $"intochat-vpk-azsign-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(trustedSignMetadata, metadata.ToJsonString(IndentedJson), Utf8NoBom, cancellationToken);
        }

        try
        {
            var vpkArgs = BuildVelopackArguments(options, bundleDir, outputDir, channel, trustedSignMetadata);
            await OsBundleStage.RunCheckedAsync(
                "dotnet",
                vpkArgs,
                options.RepoRoot,
                cancellationToken,
                forwardEnv: ChildEnvironmentPolicyForwardList());
        }
        finally
        {
            if (trustedSignMetadata is not null && File.Exists(trustedSignMetadata))
            {
                File.Delete(trustedSignMetadata);
            }
        }

        var checksums = new List<(string FileName, string Sha256)>();

        if (options.Platform.IsWindowsDesktop())
        {
            await EmitWindowsDistributionAliasesAsync(options, bundleDir, outputDir, checksums, cancellationToken);
        }
        else if (options.Platform.IsMacOsDesktop())
        {
            await EmitMacOsDistributionAliasesAsync(options, bundleDir, outputDir, checksums, cancellationToken);
        }
        else if (options.Platform.IsLinuxDesktop())
        {
            await EmitLinuxDistributionAliasesAsync(options, bundleDir, outputDir, checksums, cancellationToken);
        }
        else
        {
            throw new InvalidOperationException($"Unsupported desktop target '{options.Platform}'.");
        }

        foreach (var vpkAsset in Directory.GetFiles(outputDir))
        {
            var name = Path.GetFileName(vpkAsset);
            if (name.StartsWith("SHA256SUMS", StringComparison.OrdinalIgnoreCase) || name is "VERSION" or "latest.json")
            {
                continue;
            }

            if (checksums.All(c => !string.Equals(c.FileName, name, StringComparison.Ordinal)))
            {
                checksums.Add((name, ComputeSha256(vpkAsset)));
            }
        }

        await WriteSha256SumsAsync(Path.Combine(outputDir, $"SHA256SUMS.{options.Platform.ToToken()}"), checksums, cancellationToken);
    }

    public static async Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = OsBundleStage.AssertInputs(options.RepoRoot, options.Platform, options.SkipFlutter);

        var uiDir = Path.Combine(options.RepoRoot, "ui");
        var outputDir = options.ResolveOutputDir();
        Directory.CreateDirectory(outputDir);
        var toolchain = new FlutterToolchain(uiDir);
        var version = options.Stamp.Version;
        var checksums = new List<(string FileName, string Sha256)>();

        if (options.Platform == ClientPlatform.Android)
        {
            var builtApk = options.SkipFlutter
                ? RequireFile(Path.Combine(uiDir, "build", "app", "outputs", "flutter-apk", "app-release.apk"), "Android release APK")
                : await toolchain.BuildAndroidApkAsync(release: true, uiBase: null, cancellationToken);

            var stable = CopyToOutput(builtApk, outputDir, "intochat-android.apk");
            var versioned = CopyToOutput(builtApk, outputDir, $"intochat-{version}-android.apk");
            checksums.Add(("intochat-android.apk", ComputeSha256(stable)));
            checksums.Add(($"intochat-{version}-android.apk", ComputeSha256(versioned)));
        }
        else if (options.Platform == ClientPlatform.Ios)
        {
            var runnerApp = options.SkipFlutter
                ? Path.Combine(uiDir, "build", "ios", "iphoneos", "Runner.app")
                : await toolchain.BuildIosAsync(release: true, codesign: false, uiBase: null, cancellationToken);
            if (!Directory.Exists(runnerApp))
            {
                throw new InvalidOperationException($"iOS Runner.app not found at '{runnerApp}'.");
            }

            var ipaStage = Path.Combine(Path.GetTempPath(), $"intochat-ipa-{Guid.NewGuid():N}");
            try
            {
                var payloadDir = Path.Combine(ipaStage, "Payload");
                Directory.CreateDirectory(payloadDir);
                OsBundleStage.CopyDirectoryPreservingLinks(runnerApp, Path.Combine(payloadDir, "Runner.app"));

                var versionedIpaName = $"intochat-{version}-ios-unsigned.ipa";
                var versionedIpaPath = Path.Combine(outputDir, versionedIpaName);
                if (File.Exists(versionedIpaPath)) { File.Delete(versionedIpaPath); }

                if (!OperatingSystem.IsWindows())
                {
                    await OsBundleStage.RunCheckedAsync("zip", ["-r", "-y", versionedIpaPath, "Payload"], ipaStage, cancellationToken);
                }
                else
                {
                    ZipFile.CreateFromDirectory(ipaStage, versionedIpaPath, CompressionLevel.Optimal, includeBaseDirectory: false);
                }

                var stableIpaPath = CopyToOutput(versionedIpaPath, outputDir, "intochat-ios-unsigned.ipa");
                checksums.Add((versionedIpaName, ComputeSha256(versionedIpaPath)));
                checksums.Add(("intochat-ios-unsigned.ipa", ComputeSha256(stableIpaPath)));
            }
            finally
            {
                if (Directory.Exists(ipaStage)) { Directory.Delete(ipaStage, recursive: true); }
            }
        }
        else
        {
            throw new InvalidOperationException($"'{options.Platform}' is not a mobile target.");
        }

        await WriteSha256SumsAsync(Path.Combine(outputDir, $"SHA256SUMS.{options.Platform.ToToken()}"), checksums, cancellationToken);
    }

    public static (string PackDir, string MainExe) ResolveVelopackPackTarget(ClientPlatform platform, string bundleDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleDir);
        var layout = new OsBundleLayout(bundleDir, platform);

        if (platform.IsMacOsDesktop())
        {
            var appDir = Directory.Exists(layout.MacAppBundleDir) ? layout.MacAppBundleDir : bundleDir;
            var macMain = ResolveMacMainExecutable(appDir);
            return (appDir, macMain);
        }

        var flutterExe = platform.FlutterExecutableName();
        if (File.Exists(Path.Combine(bundleDir, flutterExe)))
        {
            return (bundleDir, flutterExe);
        }

        var kernelExe = platform.KernelExecutableName();
        return (bundleDir, kernelExe);
    }

    internal static List<string> BuildVelopackArguments(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        string channel,
        string? trustedSignMetadataPath = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var (packDir, mainExe) = ResolveVelopackPackTarget(options.Platform, bundleDir);

        List<string> args =
        [
            "tool", "run", "vpk", "--",
            "--yes",
            "--skip-updates",
            "pack",
            "--packId", ClientPlatformTargets.PackId,
            "--packTitle", ClientPlatformTargets.AppTitle,
            "--packAuthors", ClientPlatformTargets.AppAuthors,
            "--packVersion", options.Stamp.Version,
            "--packDir", packDir,
            "--mainExe", mainExe,
            "--channel", channel,
            "--outputDir", outputDir,
        ];

        if (options.Platform.IsWindowsDesktop())
        {
            var ico = Path.Combine(options.RepoRoot, "ui", "windows", "runner", "resources", "app_icon.ico");
            if (File.Exists(ico))
            {
                args.Add("--icon");
                args.Add(ico);
            }

            if (!string.IsNullOrWhiteSpace(trustedSignMetadataPath))
            {
                args.Add("--azureTrustedSignFile");
                args.Add(trustedSignMetadataPath);
            }
        }
        else if (options.Platform.IsMacOsDesktop())
        {
            args.Add("--bundleId");
            args.Add(ClientPlatformTargets.MacBundleId);

            var icns = Path.Combine(packDir, "Contents", "Resources", "AppIcon.icns");
            if (File.Exists(icns))
            {
                args.Add("--icon");
                args.Add(icns);
            }

            if (options.EffectiveSignAppIdentity is { } signAppIdentity)
            {
                args.Add("--signAppIdentity");
                args.Add(signAppIdentity);
            }

            if (options.EffectiveSignInstallIdentity is { } signInstallIdentity)
            {
                args.Add("--signInstallIdentity");
                args.Add(signInstallIdentity);
            }

            if (options.EffectiveEntitlementsPath is { } entitlementsPath)
            {
                args.Add("--signEntitlements");
                args.Add(entitlementsPath);
            }

            if (options.EffectiveNotaryProfile is { } notaryProfile)
            {
                args.Add("--notaryProfile");
                args.Add(notaryProfile);
            }
        }
        else if (options.Platform.IsLinuxDesktop())
        {
            var png = Path.Combine(options.RepoRoot, "ui", "web", "icons", "Icon-512.png");
            if (File.Exists(png))
            {
                args.Add("--icon");
                args.Add(png);
            }
            args.Add("--categories");
            args.Add("Network;Chat;Utility;Development;");
        }

        return args;
    }

    private static string ResolveMacMainExecutable(string appBundleDir)
    {
        var macOsDir = Path.Combine(appBundleDir, "Contents", "MacOS");
        var defaultExe = ClientPlatformTargets.FlutterDesktopBinaryBaseName;
        if (File.Exists(Path.Combine(macOsDir, defaultExe)))
        {
            return defaultExe;
        }

        if (Directory.Exists(macOsDir))
        {
            var firstBin = Directory.GetFiles(macOsDir)
                .Select(Path.GetFileName)
                .FirstOrDefault(static name => !string.IsNullOrWhiteSpace(name) && !string.Equals(name, "UpdateMac", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(firstBin))
            {
                return firstBin;
            }
        }

        return defaultExe;
    }

    private static IReadOnlyList<string> ChildEnvironmentPolicyForwardList() =>
    [
        .. IntoChat.OS.Boot.Contracts.ChildEnvironmentPolicy.CloudCliVariables,
        "APPLE_SIGN_APP_IDENTITY",
        "APPLE_SIGN_INSTALL_IDENTITY",
        "APPLE_SIGN_ENTITLEMENTS_PATH",
        "APPLE_NOTARY_PROFILE",
    ];

    private static async Task TryDownloadPriorVelopackFeedAsync(
        string repoRoot,
        string outputDir,
        string channel,
        CancellationToken cancellationToken)
    {
        var result = await HostProcess.RunAsync(new HostProcessRequest("dotnet", [
            "tool", "run", "vpk", "--",
            "--yes",
            "--skip-updates",
            "download", "github",
            "--repoUrl", ClientPlatformTargets.GitHubRepoUrl,
            "--channel", channel,
            "--outputDir", outputDir,
        ])
        {
            WorkingDirectory = repoRoot,
            Forward = ["GITHUB_TOKEN"],
        }, cancellationToken);

        // First Velopack release on a channel has no prior releases.<channel>.json asset yet; pack proceeds as full release.
        _ = result;
    }

    private static async Task EmitWindowsDistributionAliasesAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken cancellationToken)
    {
        var version = options.Stamp.Version;
        var rid = options.Platform.ToToken();
        var vpkSetup = FirstExisting(outputDir, $"{ClientPlatformTargets.PackId}-win-Setup.exe", $"{ClientPlatformTargets.PackId}-Setup.exe")
            ?? throw new InvalidOperationException($"Velopack did not produce a Windows Setup.exe in '{outputDir}'.");

        var stableSetup = CopyToOutput(vpkSetup, outputDir, $"IntoChat-Setup-{rid}.exe");
        var versionedSetup = CopyToOutput(vpkSetup, outputDir, $"IntoChat-Setup-{version}-{rid}.exe");

        var versionedZipName = $"intochat-{version}-{rid}.zip";
        var versionedZipPath = Path.Combine(outputDir, versionedZipName);
        if (File.Exists(versionedZipPath)) { File.Delete(versionedZipPath); }
        ZipFile.CreateFromDirectory(bundleDir, versionedZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        var stableZipPath = CopyToOutput(versionedZipPath, outputDir, $"intochat-{rid}.zip");

        var zipSha = ComputeSha256(versionedZipPath);
        checksums.Add(($"IntoChat-Setup-{rid}.exe", ComputeSha256(stableSetup)));
        checksums.Add(($"IntoChat-Setup-{version}-{rid}.exe", ComputeSha256(versionedSetup)));
        checksums.Add((versionedZipName, zipSha));
        checksums.Add(($"intochat-{rid}.zip", ComputeSha256(stableZipPath)));

        await File.WriteAllTextAsync(Path.Combine(outputDir, "VERSION"), $"{version}\n", Utf8NoBom, cancellationToken);
        var latest = new JsonObject
        {
            ["version"] = version,
            ["channel"] = options.Stamp.Channel,
            ["assets"] = new JsonObject
            {
                [rid] = new JsonObject
                {
                    ["url"] = $"https://releases.{options.Stamp.PublicDomain}/{options.Stamp.Channel}/{version}/{versionedZipName}",
                    ["sha256"] = zipSha,
                },
            },
        };
        var latestText = latest.ToJsonString(IndentedJson).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        await File.WriteAllTextAsync(Path.Combine(outputDir, "latest.json"), latestText, Utf8NoBom, cancellationToken);
        await WriteSha256SumsAsync(Path.Combine(outputDir, "SHA256SUMS"), checksums, cancellationToken);

        var shaToken = options.Platform == ClientPlatform.WinArm64
            ? "PENDING_RELEASE_SHA256_WIN_ARM64"
            : "PENDING_RELEASE_SHA256_WIN_X64";
        await StampTemplateIfPresentAsync(
            Path.Combine(options.RepoRoot, "eng", "release", "winget", "IntoChat.OS.yaml"),
            Path.Combine(outputDir, "winget", "IntoChat.OS.yaml"),
            options.Stamp,
            (shaToken, zipSha),
            cancellationToken);
    }

    private static async Task EmitMacOsDistributionAliasesAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken cancellationToken)
    {
        var version = options.Stamp.Version;
        var rid = options.Platform.ToToken();
        var archSuffix = options.Platform == ClientPlatform.OsxX64 ? "x64" : "arm64";
        var versionedTarName = $"intochat-{version}-{rid}.tar.gz";
        var versionedTarPath = Path.Combine(outputDir, versionedTarName);
        await CreateTarGzAsync(bundleDir, versionedTarPath, cancellationToken);
        var stableTarPath = CopyToOutput(versionedTarPath, outputDir, $"intochat-{rid}.tar.gz");
        var tarSha = ComputeSha256(versionedTarPath);

        checksums.Add((versionedTarName, tarSha));
        checksums.Add(($"intochat-{rid}.tar.gz", ComputeSha256(stableTarPath)));

        var vpkPkg = Directory.GetFiles(outputDir, "*.pkg").FirstOrDefault();
        if (vpkPkg is not null)
        {
            var stablePkg = CopyToOutput(vpkPkg, outputDir, $"IntoChat-macos-{archSuffix}.pkg");
            checksums.Add(($"IntoChat-macos-{archSuffix}.pkg", ComputeSha256(stablePkg)));

            if (OperatingSystem.IsMacOS())
            {
                var dmgStage = Path.Combine(Path.GetTempPath(), $"intochat-dmg-{Guid.NewGuid():N}");
                Directory.CreateDirectory(dmgStage);
                try
                {
                    var layout = new OsBundleLayout(bundleDir, options.Platform);
                    if (Directory.Exists(layout.MacAppBundleDir))
                    {
                        OsBundleStage.CopyDirectoryPreservingLinks(
                            layout.MacAppBundleDir,
                            Path.Combine(dmgStage, ClientPlatformTargets.MacAppBundleFolderName));
                        File.CreateSymbolicLink(Path.Combine(dmgStage, "Applications"), "/Applications");
                    }
                    else
                    {
                        File.Copy(vpkPkg, Path.Combine(dmgStage, "Install IntoChat OS.pkg"));
                    }

                    var stableDmg = Path.Combine(outputDir, $"IntoChat-macos-{archSuffix}.dmg");
                    if (File.Exists(stableDmg)) { File.Delete(stableDmg); }
                    await OsBundleStage.RunCheckedAsync("hdiutil", [
                        "create", "-volname", ClientPlatformTargets.AppTitle, "-srcfolder", dmgStage, "-ov", "-format", "UDZO", stableDmg,
                    ], options.RepoRoot, cancellationToken);
                    var versionedDmg = CopyToOutput(stableDmg, outputDir, $"IntoChat-{version}-macos-{archSuffix}.dmg");
                    checksums.Add(($"IntoChat-macos-{archSuffix}.dmg", ComputeSha256(stableDmg)));
                    checksums.Add(($"IntoChat-{version}-macos-{archSuffix}.dmg", ComputeSha256(versionedDmg)));
                }
                finally
                {
                    if (Directory.Exists(dmgStage)) { Directory.Delete(dmgStage, recursive: true); }
                }
            }
        }

        var shaToken = options.Platform == ClientPlatform.OsxX64
            ? "PENDING_RELEASE_SHA256_OSX_X64"
            : "PENDING_RELEASE_SHA256_OSX_ARM64";
        await StampTemplateIfPresentAsync(
            Path.Combine(options.RepoRoot, "eng", "release", "homebrew", "intochat.rb"),
            Path.Combine(outputDir, "homebrew", "intochat.rb"),
            options.Stamp,
            (shaToken, tarSha),
            cancellationToken);
    }

    private static async Task EmitLinuxDistributionAliasesAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken cancellationToken)
    {
        var version = options.Stamp.Version;
        var rid = options.Platform.ToToken();
        var archAlias = options.Platform == ClientPlatform.LinuxArm64 ? "aarch64" : "x86_64";
        var vpkAppImage = Directory.GetFiles(outputDir, "*.AppImage").FirstOrDefault()
            ?? throw new InvalidOperationException($"Velopack did not produce a Linux .AppImage in '{outputDir}'.");

        var stableAppImage = CopyToOutput(vpkAppImage, outputDir, $"IntoChat-linux-{archAlias}.AppImage");
        OsBundleStage.SetExecutableIfPosix(stableAppImage);
        checksums.Add(($"IntoChat-linux-{archAlias}.AppImage", ComputeSha256(stableAppImage)));

        var versionedTarName = $"intochat-{version}-{rid}.tar.gz";
        var versionedTarPath = Path.Combine(outputDir, versionedTarName);
        await CreateTarGzAsync(bundleDir, versionedTarPath, cancellationToken);
        var stableTarPath = CopyToOutput(versionedTarPath, outputDir, $"intochat-{rid}.tar.gz");

        checksums.Add((versionedTarName, ComputeSha256(versionedTarPath)));
        checksums.Add(($"intochat-{rid}.tar.gz", ComputeSha256(stableTarPath)));
    }

    private static async Task CreateTarGzAsync(string sourceDir, string targetPath, CancellationToken cancellationToken)
    {
        if (File.Exists(targetPath)) { File.Delete(targetPath); }
        if (!OperatingSystem.IsWindows())
        {
            await OsBundleStage.RunCheckedAsync("tar", ["-czf", targetPath, "-C", sourceDir, "."], sourceDir, cancellationToken);
            return;
        }

        await using var fs = File.Create(targetPath);
        await using var gz = new GZipStream(fs, CompressionLevel.Optimal);
        await TarFile.CreateFromDirectoryAsync(sourceDir, gz, includeBaseDirectory: false, cancellationToken);
    }

    private static async Task StampTemplateIfPresentAsync(
        string templatePath,
        string outputPath,
        ReleaseStamp stamp,
        (string Token, string Sha256) digest,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(templatePath)) { return; }
        var rendered = (await File.ReadAllTextAsync(templatePath, cancellationToken))
            .Replace("PENDING_RELEASE_VERSION", stamp.Version, StringComparison.Ordinal)
            .Replace("PENDING_RELEASE_CHANNEL", stamp.Channel, StringComparison.Ordinal)
            .Replace(digest.Token, digest.Sha256, StringComparison.Ordinal);

        if (!string.Equals(stamp.PublicDomain, ClientPlatformTargets.DefaultPublicDomain, StringComparison.Ordinal))
        {
            rendered = rendered.Replace(ClientPlatformTargets.DefaultPublicDomain, stamp.PublicDomain, StringComparison.Ordinal);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        await File.WriteAllTextAsync(outputPath, rendered.Replace("\r\n", "\n", StringComparison.Ordinal), Utf8NoBom, cancellationToken);
    }

    private static async Task WriteSha256SumsAsync(
        string path,
        IReadOnlyList<(string FileName, string Sha256)> entries,
        CancellationToken cancellationToken)
    {
        var lines = entries
            .DistinctBy(static e => e.FileName, StringComparer.Ordinal)
            .OrderBy(static e => e.FileName, StringComparer.Ordinal)
            .Select(static e => $"{e.Sha256}  {e.FileName}");
        await File.WriteAllTextAsync(path, string.Join('\n', lines) + "\n", Utf8NoBom, cancellationToken);
    }

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string CopyToOutput(string sourcePath, string outputDir, string targetName)
    {
        var dest = Path.Combine(outputDir, targetName);
        if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourcePath, dest, overwrite: true);
        }
        return dest;
    }

    private static string? FirstExisting(string dir, params string[] names)
        => names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);

    private static string RequireFile(string path, string description)
        => File.Exists(path) ? path : throw new InvalidOperationException($"{description} not found at '{path}'.");
}
