using System.Text;
using System.Text.Json;
using IntoChat.OS.Host.Execution;

namespace IntoChat.OS.Release.Distribution;

public static partial class DesktopDistributionPackager
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var bundleDir = options.ResolveBundleDir();
        if (!Directory.Exists(bundleDir))
        {
            throw new InvalidOperationException($"Staged desktop bundle directory '{bundleDir}' does not exist. Run 'stage-os' first.");
        }

        var outputDir = options.ResolveOutputDir();
        _ = Directory.CreateDirectory(outputDir);
        if (options.Platform.IsMacOsDesktop() && OperatingSystem.IsMacOS())
        {
            await SignMacAppInsideOutAsync(options, bundleDir, cancellationToken).ConfigureAwait(false);
        }

        var channel = options.Platform.VelopackChannel();
        await TryDownloadPriorVelopackFeedAsync(options.RepoRoot, outputDir, channel, cancellationToken).ConfigureAwait(false);
        await RunVelopackPackAsync(options, bundleDir, outputDir, channel, cancellationToken).ConfigureAwait(false);
        await DistributionAliases.FinalizeDesktopDistributionAsync(options, bundleDir, outputDir, cancellationToken).ConfigureAwait(false);
        await EmitAdditionalPlatformInstallersAsync(options, bundleDir, outputDir, cancellationToken).ConfigureAwait(false);
    }

    public static (string PackDir, string MainExe) ResolveVelopackPackTarget(ClientPlatform platform, string bundleDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleDir);
        var layout = new OsBundleLayout(bundleDir, platform);
        if (platform.IsMacOsDesktop())
        {
            var appDir = Directory.Exists(layout.MacAppBundleDir) ? layout.MacAppBundleDir : bundleDir;
            return (appDir, ResolveMacMainExecutable(appDir));
        }

        var flutterExe = platform.FlutterExecutableName();
        return File.Exists(Path.Combine(bundleDir, flutterExe))
            ? (bundleDir, flutterExe)
            : (bundleDir, platform.KernelExecutableName());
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
            "tool", "run", "vpk", "--", "--yes", "--skip-updates", "pack",
            "--packId", ClientPlatformTargets.PackId,
            "--packTitle", ClientPlatformTargets.AppTitle,
            "--packAuthors", ClientPlatformTargets.AppAuthors,
            "--packVersion", options.Stamp.Version,
            "--packDir", packDir,
            "--mainExe", mainExe,
            "--channel", channel,
            "--outputDir", outputDir,
        ];

        if (options.Platform.IsWindowsDesktop()) { AppendWindowsArgs(args, options.RepoRoot, trustedSignMetadataPath); }
        else if (options.Platform.IsMacOsDesktop()) { AppendMacOsArgs(args, options, packDir); }
        else if (options.Platform.IsLinuxDesktop()) { AppendLinuxArgs(args, options.RepoRoot); }
        return args;
    }

    internal static List<string> BuildInnoSetupArguments(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        string issPath)
    {
        ArgumentNullException.ThrowIfNull(options);
        var rid = options.Platform.ToToken();
        List<string> args =
        [
            $"/DAppVersion={options.Stamp.Version}",
            $"/DRid={rid}",
            $"/DSourceDir={bundleDir}",
            $"/DOutputDir={outputDir}",
            $"/DOutputBaseFilename=IntoChat-Setup-{options.Stamp.Version}-{rid}",
        ];
        if (options.HasAzureTrustedSigning)
        {
            var signCmd = $"AzureSignTool.exe sign -du https://intochat.io -kvu {options.AzureSigningEndpoint} -kvc {options.AzureSigningProfile} -kvi {options.AzureSigningAccount} $f";
            args.Add("/DUseSignTool=1");
            args.Add($"/Sazsign={signCmd}");
        }

        args.Add(issPath);
        return args;
    }

    private static async Task RunVelopackPackAsync(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        string channel,
        CancellationToken cancellationToken)
    {
        var trustedSignMetadata = await WriteTrustedSigningMetadataIfNeededAsync(options, cancellationToken).ConfigureAwait(false);
        try
        {
            var vpkArgs = BuildVelopackArguments(options, bundleDir, outputDir, channel, trustedSignMetadata);
            await CompanionArchiveExtractor.RunCheckedAsync("dotnet", vpkArgs, options.RepoRoot, cancellationToken, ChildEnvironmentPolicyForwardList()).ConfigureAwait(false);
        }
        finally
        {
            if (trustedSignMetadata is not null && File.Exists(trustedSignMetadata)) { File.Delete(trustedSignMetadata); }
        }
    }

    private static void AppendWindowsArgs(List<string> args, string repoRoot, string? trustedSignMetadataPath)
    {
        var ico = Path.Combine(repoRoot, "ui", "windows", "runner", "resources", "app_icon.ico");
        if (File.Exists(ico)) { args.AddRange(["--icon", ico]); }
        if (!string.IsNullOrWhiteSpace(trustedSignMetadataPath)) { args.AddRange(["--azureTrustedSignFile", trustedSignMetadataPath]); }
    }

    private static void AppendMacOsArgs(List<string> args, DistributionOptions options, string packDir)
    {
        args.AddRange(["--bundleId", ClientPlatformTargets.MacBundleId]);
        var icns = Path.Combine(packDir, "Contents", "Resources", "AppIcon.icns");
        if (File.Exists(icns)) { args.AddRange(["--icon", icns]); }
        if (options.EffectiveSignAppIdentity is { } signApp) { args.AddRange(["--signAppIdentity", signApp]); }
        if (options.EffectiveSignInstallIdentity is { } signInst) { args.AddRange(["--signInstallIdentity", signInst]); }
        if (options.EffectiveEntitlementsPath is { } entitlements) { args.AddRange(["--signEntitlements", entitlements]); }
        if (options.EffectiveNotaryProfile is { } notary) { args.AddRange(["--notaryProfile", notary]); }
    }

    private static void AppendLinuxArgs(List<string> args, string repoRoot)
    {
        var png = Path.Combine(repoRoot, "ui", "web", "icons", "Icon-512.png");
        if (File.Exists(png)) { args.AddRange(["--icon", png]); }
        args.AddRange(["--categories", "Network;Chat;Utility;Development;"]);
    }

    private static async Task<string?> WriteTrustedSigningMetadataIfNeededAsync(DistributionOptions options, CancellationToken ct)
    {
        if (!options.Platform.IsWindowsDesktop() || !options.HasAzureTrustedSigning) { return null; }
        var metadata = new TrustedSigningMetadata(options.AzureSigningEndpoint!, options.AzureSigningAccount!, options.AzureSigningProfile!);
        var path = Path.Combine(Path.GetTempPath(), $"intochat-vpk-azsign-{Guid.NewGuid():N}.json");
        var json = JsonSerializer.Serialize(metadata, ReleaseJsonContext.Default.TrustedSigningMetadata);
        await File.WriteAllTextAsync(path, json, Utf8NoBom, ct).ConfigureAwait(false);
        return path;
    }

    private static string ResolveMacMainExecutable(string appBundleDir)
    {
        var macOsDir = Path.Combine(appBundleDir, "Contents", "MacOS");
        var defaultExe = ClientPlatformTargets.FlutterDesktopBinaryBaseName;
        if (File.Exists(Path.Combine(macOsDir, defaultExe))) { return defaultExe; }

        if (Directory.Exists(macOsDir))
        {
            var firstBin = Directory.GetFiles(macOsDir)
                .Select(Path.GetFileName)
                .FirstOrDefault(static name => !string.IsNullOrWhiteSpace(name) && !string.Equals(name, "UpdateMac", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(firstBin)) { return firstBin; }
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

    private static async Task TryDownloadPriorVelopackFeedAsync(string repoRoot, string outputDir, string channel, CancellationToken ct)
    {
        _ = await HostProcess.RunAsync(new HostProcessRequest("dotnet", [
            "tool", "run", "vpk", "--", "--yes", "--skip-updates", "download", "github",
            "--repoUrl", ClientPlatformTargets.GitHubRepoUrl, "--channel", channel, "--outputDir", outputDir,
        ])
        { WorkingDirectory = repoRoot, Forward = ["GITHUB_TOKEN"] }, ct).ConfigureAwait(false);
    }
}
