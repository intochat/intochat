using System.Text;
using System.Text.Json;
using IntoChat.Host.Execution;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Release.Distribution;

/// <summary>
/// Windows MSIX packager (&lt;500 MB installer budget, zero admin elevation prompt, clean
/// <c>LocalCache\IntoChat\models</c> uninstall) + Wave 0 perception manifest staging +
/// macOS Time Machine backup exclusion helper.
/// </summary>
public static class MsixDistributionPackager
{
    public const long MaxBundledInstallerBytes = 500L * 1024L * 1024L;
    public const long MaxMsixCoreBudgetBytes = 220L * 1024L * 1024L;
    public const long MaxWave0PerceptionBytes = 450L * 1024L * 1024L;
    public const string DefaultPackageIdentityName = "DigitalBrainTech.IntoChatOS";
    public const string DefaultPublisher = "CN=Digital Brain Tech";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static ModelManifest[] GetWave0BundledManifests()
        => OfficialModelCatalog.All
            .Where(static m => m.Zone == DistributionZone.Bundled)
            .ToArray();

    public static long ComputeWave0TotalBytes()
        => GetWave0BundledManifests()
            .SelectMany(static m => m.Artifacts)
            .Sum(static a => a.Bytes);

    public static string StageWave0PerceptionManifest(OsBundleLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var wave0 = GetWave0BundledManifests();
        var totalBytes = ComputeWave0TotalBytes();
        if (totalBytes > MaxWave0PerceptionBytes)
        {
            throw new InvalidOperationException(
                $"Wave 0 bundled perception assets ({totalBytes} B) exceed the {MaxWave0PerceptionBytes} B (<210 MiB) installer budget.");
        }

        var runtimeDir = Path.GetDirectoryName(layout.RuntimeBinDir) ?? layout.RootDir;
        Directory.CreateDirectory(runtimeDir);
        var manifestPath = Path.Combine(runtimeDir, "wave0-perception-manifest.json");
        var json = JsonSerializer.Serialize(wave0, AiContractsJson.Default.ModelManifestArray);
        File.WriteAllText(manifestPath, json, Utf8NoBom);
        return manifestPath;
    }

    public static void AssertStrictRuntimeBinaries(OsBundleLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var missing = new List<string>();
        var isWindows = layout.Platform.IsWindowsDesktop();

        var nativeLib = OsBundleStage.ResolveNativeLibraryFileName(layout.Platform, "intochat_net");
        if (!HasNonEmptyFile(Path.Combine(layout.RuntimeBinDir, nativeLib)))
        {
            missing.Add(nativeLib);
        }

        var llamaServer = isWindows ? "llama-server.exe" : "llama-server";
        if (!HasNonEmptyFile(Path.Combine(layout.RuntimeBinDir, llamaServer)))
        {
            missing.Add(llamaServer);
        }

        var pgRust = isWindows ? "pgrust.exe" : "pgrust";
        var postgres = isWindows ? "postgres.exe" : "postgres";
        if (!HasNonEmptyFile(Path.Combine(layout.RuntimeBinDir, pgRust))
            && !HasNonEmptyFile(Path.Combine(layout.RuntimeBinDir, postgres)))
        {
            missing.Add($"{pgRust} or {postgres}");
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"StrictBundle validation failed: missing or empty runtime binaries in '{layout.RuntimeBinDir}': {string.Join(", ", missing)}.");
        }

        var totalBytes = ComputeDirectorySizeBytes(layout.RootDir);
        if (totalBytes > MaxMsixCoreBudgetBytes)
        {
            throw new InvalidOperationException(
                $"StrictBundle validation failed: staged bundle size ({totalBytes} B) exceeds the {MaxMsixCoreBudgetBytes} B (<220 MiB) MSIX core budget.");
        }
    }

    private static bool HasNonEmptyFile(string path)
        => File.Exists(path) && new FileInfo(path).Length > 0;

    private static long ComputeDirectorySizeBytes(string rootDir)
    {
        if (!Directory.Exists(rootDir))
        {
            return 0;
        }

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(rootDir, "*", SearchOption.AllDirectories))
        {
            total += new FileInfo(file).Length;
        }

        return total;
    }

    public static string ResolveModelCacheRoot(
        string? packageFamilyName = null,
        string? localAppData = null,
        string? userProfile = null)
    {
        if (!string.IsNullOrWhiteSpace(packageFamilyName))
        {
            var appData = string.IsNullOrWhiteSpace(localAppData)
                ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
                : localAppData.Trim();
            return Path.Combine(appData, "Packages", packageFamilyName.Trim(), "LocalCache", "IntoChat", "models");
        }

        var profile = string.IsNullOrWhiteSpace(userProfile)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : userProfile.Trim();
        return Path.Combine(profile, ".intochat", "models");
    }

    public static string GenerateAppxManifestXml(
        ReleaseStamp stamp,
        ClientPlatform platform,
        string mainExecutable = "intochat_os_flutter_shell.exe")
    {
        ArgumentNullException.ThrowIfNull(stamp);
        var arch = platform == ClientPlatform.WinArm64 ? "arm64" : "x64";
        var msixVersion = ToFourPartMsixVersion(stamp.Version);

        return $"""
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                     xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
                     xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities"
                     IgnorableNamespaces="uap rescap">
              <Identity Name="{DefaultPackageIdentityName}"
                        Publisher="{DefaultPublisher}"
                        Version="{msixVersion}"
                        ProcessorArchitecture="{arch}" />
              <Properties>
                <DisplayName>IntoChat OS</DisplayName>
                <PublisherDisplayName>Digital Brain Tech</PublisherDisplayName>
                <Logo>Assets\StoreLogo.png</Logo>
              </Properties>
              <Dependencies>
                <TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.19041.0" MaxVersionTested="10.0.26100.0" />
              </Dependencies>
              <Resources>
                <Resource Language="en-us" />
              </Resources>
              <Applications>
                <Application Id="IntoChatOS" Executable="{mainExecutable}" EntryPoint="Windows.FullTrustApplication">
                  <uap:VisualElements DisplayName="IntoChat OS"
                                      Description="Sovereign Local-First AI Operating System"
                                      BackgroundColor="transparent"
                                      Square150x150Logo="Assets\Square150x150Logo.png"
                                      Square44x44Logo="Assets\Square44x44Logo.png" />
                </Application>
              </Applications>
              <Capabilities>
                <rescap:Capability Name="runFullTrust" />
              </Capabilities>
            </Package>
            """;
    }

    public static async Task TryBuildMsixAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.Platform.IsWindowsDesktop() || !OperatingSystem.IsWindows())
        {
            return;
        }

        var mainExe = File.Exists(Path.Combine(bundleDir, options.Platform.OsLauncherExecutableName()))
            ? options.Platform.OsLauncherExecutableName()
            : options.Platform.FlutterExecutableName();
        var manifestXml = GenerateAppxManifestXml(options.Stamp, options.Platform, mainExe);
        var manifestPath = Path.Combine(bundleDir, "AppxManifest.xml");
        await File.WriteAllTextAsync(manifestPath, manifestXml, Utf8NoBom, ct).ConfigureAwait(false);

        var iconSrc = Path.Combine(options.RepoRoot, "ui", "web", "icons", "Icon-512.png");
        if (File.Exists(iconSrc))
        {
            var assetsDir = Path.Combine(bundleDir, "Assets");
            Directory.CreateDirectory(assetsDir);
            foreach (var assetName in new[] { "StoreLogo.png", "Square150x150Logo.png", "Square44x44Logo.png" })
            {
                File.Copy(iconSrc, Path.Combine(assetsDir, assetName), overwrite: true);
            }
        }

        if (!ExecutableLocator.TryResolve("makeappx.exe", out var makeAppx) || string.IsNullOrWhiteSpace(makeAppx))
        {
            return;
        }

        var rid = options.Platform.ToToken();
        var msixOut = Path.Combine(outputDir, $"IntoChat-{options.Stamp.Version}-{rid}.msix");
        await CompanionArchiveExtractor.RunCheckedAsync(
            makeAppx,
            ["pack", "/d", bundleDir, "/p", msixOut, "/o"],
            options.RepoRoot,
            ct).ConfigureAwait(false);
    }

    public static async Task ApplyMacOsBackupExclusionAsync(string modelCacheDir, CancellationToken ct = default)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(modelCacheDir) || !Directory.Exists(modelCacheDir))
        {
            return;
        }

        _ = await HostProcess.RunAsync(
            new HostProcessRequest("xattr", ["-w", "com.apple.metadata:com_apple_backup_excludeItem", "com.apple.backupd", modelCacheDir]),
            ct).ConfigureAwait(false);
    }

    private static string ToFourPartMsixVersion(string semVer)
    {
        var core = semVer.Split(['-', '+'], 2)[0];
        var parts = core.Split('.');
        return parts.Length == 3 ? $"{parts[0]}.{parts[1]}.{parts[2]}.0" : "1.7.0.0";
    }
}
