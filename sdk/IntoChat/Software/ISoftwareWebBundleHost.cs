namespace IntoChat.Software;

public sealed record SoftwareWebAsset(
    Stream Content,
    string? ContentEncoding = null);

public interface ISoftwareWebBundleHost
{
    Task<string?> ReadIndexHtmlAsync(SoftwareDescriptor software, CancellationToken ct = default);

    Task<SoftwareWebAsset?> OpenAssetAsync(
        SoftwareDescriptor software,
        string assetPath,
        string? acceptEncoding,
        CancellationToken ct = default);
}
