namespace IntoChat.OS.Release.Distribution;

public static class ClientDistributionPackager
{
    public static Task PackDesktopAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => DesktopDistributionPackager.PackDesktopAsync(options, cancellationToken);

    public static Task PackMobileAsync(DistributionOptions options, CancellationToken cancellationToken = default)
        => MobileDistributionPackager.PackMobileAsync(options, cancellationToken);

    public static (string PackDir, string MainExe) ResolveVelopackPackTarget(ClientPlatform platform, string bundleDir)
        => DesktopDistributionPackager.ResolveVelopackPackTarget(platform, bundleDir);

    internal static List<string> BuildVelopackArguments(
        DistributionOptions options,
        string bundleDir,
        string outputDir,
        string channel,
        string? trustedSignMetadataPath = null)
        => DesktopDistributionPackager.BuildVelopackArguments(options, bundleDir, outputDir, channel, trustedSignMetadataPath);

    public static string ComputeSha256(string filePath)
        => DistributionAliases.ComputeSha256(filePath);
}
