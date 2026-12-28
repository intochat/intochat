namespace IntoChat.Sdk.AI;

/// <summary>
/// Advertised LAN peer holding a verified model or file blob accessible over <c>iroh-blobs</c> QUIC.
/// </summary>
public sealed record LanPeerBlobMatch(
    string PeerName,
    string ProviderEndpointAddr,
    string Blake3Hex,
    long TotalBytes);

/// <summary>
/// Pure SDK seam allowing <c>ModelTransferWorker</c> / <c>ResumableCasDownloader</c> to hydrate
/// verified model artifacts from trusted LAN peers over <c>iroh-blobs</c> without a peer-software
/// dependency on <c>software/intochat/mesh</c>.
/// </summary>
public interface IPeerModelBlobSource
{
    void AdvertiseVerifiedBlob(string sha256Hex, string peerName, ReadOnlySpan<byte> data);

    Task<LanPeerBlobMatch?> TryFindLanPeerWithHashAsync(string sha256Hex, CancellationToken ct = default);

    Task<byte[]?> FetchVerifiedBlobAsync(
        LanPeerBlobMatch match,
        string expectedSha256Hex,
        Func<long, long, CancellationToken, Task>? onProgress = null,
        CancellationToken ct = default);
}
