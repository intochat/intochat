using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace IntoChat.Release.Distribution;

internal static class DistributionAliases
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task FinalizeDesktopDistributionAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        CancellationToken ct)
    {
        var checksums = new List<(string FileName, string Sha256)>();
        if (options.Platform.IsWindowsDesktop()) { await EmitWindowsAsync(options, bundleDir, outputDir, checksums, ct).ConfigureAwait(false); }
        else if (options.Platform.IsMacOsDesktop()) { await EmitMacOsAsync(options, bundleDir, outputDir, checksums, ct).ConfigureAwait(false); }
        else if (options.Platform.IsLinuxDesktop()) { await EmitLinuxAsync(options, bundleDir, outputDir, checksums, ct).ConfigureAwait(false); }
        else { throw new InvalidOperationException($"Unsupported desktop target '{options.Platform}'."); }

        foreach (var vpkAsset in Directory.GetFiles(outputDir))
        {
            var name = Path.GetFileName(vpkAsset);
            if (name.StartsWith("SHA256SUMS", StringComparison.OrdinalIgnoreCase)
                || name is "VERSION" or "latest.json"
                || name.StartsWith("assets.", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (name.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase)
                && !name.Contains(options.Stamp.Version, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (checksums.All(c => !string.Equals(c.FileName, name, StringComparison.Ordinal))) { checksums.Add((name, ComputeSha256(vpkAsset))); }
        }

        await WriteSha256SumsAsync(Path.Combine(outputDir, $"SHA256SUMS.{options.Platform.ToToken()}"), checksums, ct).ConfigureAwait(false);
    }

    public static Task WriteSha256SumsAsync(string path, IReadOnlyList<(string FileName, string Sha256)> entries, CancellationToken ct)
    {
        var lines = entries.DistinctBy(static e => e.FileName, StringComparer.Ordinal).OrderBy(static e => e.FileName, StringComparer.Ordinal).Select(static e => $"{e.Sha256}  {e.FileName}");
        return File.WriteAllTextAsync(path, string.Join('\n', lines) + "\n", Utf8NoBom, ct);
    }

    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string CopyToOutput(string sourcePath, string outputDir, string targetName)
    {
        var dest = Path.Combine(outputDir, targetName);
        if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(sourcePath, dest, overwrite: true);
        }

        return dest;
    }

    public static string MoveToOutput(string sourcePath, string outputDir, string targetName)
    {
        var dest = Path.Combine(outputDir, targetName);
        if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(sourcePath, dest, overwrite: true);
        }

        return dest;
    }

    private static async Task EmitWindowsAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken ct)
    {
        var rid = options.Platform.ToToken();
        var vpkSetup = new[] { $"{ClientPlatformTargets.PackId}-{rid}-Setup.exe", $"{ClientPlatformTargets.PackId}-win-Setup.exe", $"{ClientPlatformTargets.PackId}-Setup.exe" }
            .Select(n => Path.Combine(outputDir, n)).FirstOrDefault(File.Exists)
            ?? throw new InvalidOperationException($"Velopack did not produce a Windows Setup.exe in '{outputDir}'.");

        var stableSetupName = $"IntoChat-Setup-{rid}.exe";
        var stableSetup = MoveToOutput(vpkSetup, outputDir, stableSetupName);
        var setupSha = ComputeSha256(stableSetup);
        var stableZipName = $"intochat-{rid}.zip";
        var stableZipPath = Path.Combine(outputDir, stableZipName);
        if (File.Exists(stableZipPath)) { File.Delete(stableZipPath); }
        ZipFile.CreateFromDirectory(bundleDir, stableZipPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        var zipSha = ComputeSha256(stableZipPath);

        checksums.AddRange([(stableSetupName, setupSha), (stableZipName, zipSha)]);
        await WriteWindowsFeedMetadataAsync(options, outputDir, rid, stableZipName, zipSha, setupSha, checksums, ct).ConfigureAwait(false);
    }

    private static async Task WriteWindowsFeedMetadataAsync(
        DistributionOptions options,
        string outputDir,
        string rid,
        string versionedZipName,
        string zipSha,
        string setupSha,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken ct)
    {
        var stamp = options.Stamp;
        await File.WriteAllTextAsync(Path.Combine(outputDir, "VERSION"), $"{stamp.Version}\n", Utf8NoBom, ct).ConfigureAwait(false);
        var latest = new LatestReleaseDocument(
            stamp.Version,
            stamp.Channel,
            new Dictionary<string, LatestReleaseAssetEntry>(StringComparer.Ordinal)
            {
                [rid] = new($"https://releases.{stamp.PublicDomain}/{stamp.Channel}/{stamp.Version}/{versionedZipName}", zipSha),
            });
        var latestText = JsonSerializer.Serialize(latest, ReleaseJsonContext.Default.LatestReleaseDocument).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
        await File.WriteAllTextAsync(Path.Combine(outputDir, "latest.json"), latestText, Utf8NoBom, ct).ConfigureAwait(false);
        await WriteSha256SumsAsync(Path.Combine(outputDir, "SHA256SUMS"), checksums, ct).ConfigureAwait(false);

        var shaToken = options.Platform == ClientPlatform.WinArm64 ? "PENDING_RELEASE_SHA256_WIN_ARM64" : "PENDING_RELEASE_SHA256_WIN_X64";
        await StampTemplateIfPresentAsync(Path.Combine(options.RepoRoot, "eng", "release", "winget", "IntoChat.yaml"), Path.Combine(outputDir, "winget", "IntoChat.yaml"), stamp, (shaToken, setupSha), ct).ConfigureAwait(false);
    }

    private static async Task EmitMacOsAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken ct)
    {
        var rid = options.Platform.ToToken();
        var archSuffix = options.Platform == ClientPlatform.OsxX64 ? "x64" : "arm64";
        var stableTarName = $"intochat-{rid}.tar.gz";
        var stableTarPath = Path.Combine(outputDir, stableTarName);
        await CompanionArchiveExtractor.CreateTarGzAsync(bundleDir, stableTarPath, ct).ConfigureAwait(false);
        var tarSha = ComputeSha256(stableTarPath);
        checksums.Add((stableTarName, tarSha));

        if (Directory.GetFiles(outputDir, "*.pkg").FirstOrDefault() is { } vpkPkg)
        {
            var stablePkg = MoveToOutput(vpkPkg, outputDir, $"IntoChat-macos-{archSuffix}.pkg");
            checksums.Add(($"IntoChat-macos-{archSuffix}.pkg", ComputeSha256(stablePkg)));
            if (OperatingSystem.IsMacOS()) { await BuildMacDmgAsync(options, bundleDir, outputDir, stablePkg, archSuffix, checksums, ct).ConfigureAwait(false); }
        }

        var shaToken = options.Platform == ClientPlatform.OsxX64 ? "PENDING_RELEASE_SHA256_OSX_X64" : "PENDING_RELEASE_SHA256_OSX_ARM64";
        await StampTemplateIfPresentAsync(Path.Combine(options.RepoRoot, "eng", "release", "homebrew", "intochat.rb"), Path.Combine(outputDir, "homebrew", "intochat.rb"), options.Stamp, (shaToken, tarSha), ct).ConfigureAwait(false);
    }

    private static async Task BuildMacDmgAsync(DistributionOptions options, string bundleDir, string outputDir, string vpkPkg, string archSuffix, List<(string FileName, string Sha256)> checksums, CancellationToken ct)
    {
        var dmgStage = Path.Combine(Path.GetTempPath(), $"intochat-dmg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dmgStage);
        try
        {
            await StageDmgContentsAsync(options, bundleDir, outputDir, vpkPkg, dmgStage, ct).ConfigureAwait(false);
            var stableDmg = Path.Combine(outputDir, $"IntoChat-macos-{archSuffix}.dmg");
            if (File.Exists(stableDmg)) { File.Delete(stableDmg); }
            await CompanionArchiveExtractor.RunCheckedAsync("hdiutil", ["create", "-volname", ClientPlatformTargets.AppTitle, "-srcfolder", dmgStage, "-ov", "-format", "UDZO", stableDmg], options.RepoRoot, ct).ConfigureAwait(false);
            checksums.Add(($"IntoChat-macos-{archSuffix}.dmg", ComputeSha256(stableDmg)));
        }
        finally
        {
            if (Directory.Exists(dmgStage)) { Directory.Delete(dmgStage, recursive: true); }
        }
    }

    private static async Task StageDmgContentsAsync(DistributionOptions options, string bundleDir, string outputDir, string vpkPkg, string dmgStage, CancellationToken ct)
    {
        var vpkZip = Directory.GetFiles(outputDir, $"{ClientPlatformTargets.PackId}*.zip").FirstOrDefault();
        if (OperatingSystem.IsMacOS() && vpkZip is not null && File.Exists(vpkZip))
        {
            await CompanionArchiveExtractor.RunCheckedAsync("ditto", ["-x", "-k", vpkZip, dmgStage], options.RepoRoot, ct).ConfigureAwait(false);
            if (options.EffectiveSignAppIdentity is null)
            {
                await DesktopDistributionPackager.VerifyMacSealAsync(Path.Combine(dmgStage, ClientPlatformTargets.MacAppBundleFolderName), options.RepoRoot, ct).ConfigureAwait(false);
            }

            File.Delete(vpkZip);
            File.CreateSymbolicLink(Path.Combine(dmgStage, "Applications"), "/Applications");
            return;
        }

        var layout = new OsBundleLayout(bundleDir, options.Platform);
        if (Directory.Exists(layout.MacAppBundleDir))
        {
            CompanionArchiveExtractor.CopyDirectoryPreservingLinks(layout.MacAppBundleDir, Path.Combine(dmgStage, ClientPlatformTargets.MacAppBundleFolderName));
            File.CreateSymbolicLink(Path.Combine(dmgStage, "Applications"), "/Applications");
            return;
        }

        File.Copy(vpkPkg, Path.Combine(dmgStage, "Install IntoChat OS.pkg"));
    }

    private static async Task EmitLinuxAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        List<(string FileName, string Sha256)> checksums,
        CancellationToken ct)
    {
        var rid = options.Platform.ToToken();
        var archAlias = options.Platform == ClientPlatform.LinuxArm64 ? "aarch64" : "x86_64";
        var vpkAppImage = Directory.GetFiles(outputDir, "*.AppImage").FirstOrDefault()
            ?? throw new InvalidOperationException($"Velopack did not produce a Linux .AppImage in '{outputDir}'.");

        var stableAppImage = MoveToOutput(vpkAppImage, outputDir, $"IntoChat-linux-{archAlias}.AppImage");
        CompanionArchiveExtractor.SetExecutableIfPosix(stableAppImage);
        checksums.Add(($"IntoChat-linux-{archAlias}.AppImage", ComputeSha256(stableAppImage)));

        var stableTarName = $"intochat-{rid}.tar.gz";
        var stableTarPath = Path.Combine(outputDir, stableTarName);
        await CompanionArchiveExtractor.CreateTarGzAsync(bundleDir, stableTarPath, ct).ConfigureAwait(false);
        checksums.Add((stableTarName, ComputeSha256(stableTarPath)));
    }

    private static async Task StampTemplateIfPresentAsync(string templatePath, string outputPath, ReleaseStamp stamp, (string Token, string Sha256) digest, CancellationToken ct)
    {
        if (!File.Exists(templatePath)) { return; }
        var rendered = (await File.ReadAllTextAsync(templatePath, ct).ConfigureAwait(false))
            .Replace("PENDING_RELEASE_VERSION", stamp.Version, StringComparison.Ordinal)
            .Replace("PENDING_RELEASE_CHANNEL", stamp.Channel, StringComparison.Ordinal)
            .Replace(digest.Token, digest.Sha256, StringComparison.Ordinal);

        if (!string.Equals(stamp.PublicDomain, ClientPlatformTargets.DefaultPublicDomain, StringComparison.Ordinal))
        {
            rendered = rendered.Replace(ClientPlatformTargets.DefaultPublicDomain, stamp.PublicDomain, StringComparison.Ordinal);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
        await File.WriteAllTextAsync(outputPath, rendered.Replace("\r\n", "\n", StringComparison.Ordinal), Utf8NoBom, ct).ConfigureAwait(false);
    }
}
