using System.Collections.Concurrent;
using System.Security.Cryptography;
using IntoChat.Sdk.AI;
using IntoChat.Software.Mesh.Runtime.Mesh.Transport;
using IntoChat.Telemetry;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Blobs;

/// <summary>
/// LAN P2P AI model and large-file blob source backed by <c>intochat_net</c> (<c>iroh-blobs</c>
/// BLAKE3 verified streaming over QUIC). Plugs into <c>ResumableCasDownloader</c> /
/// <c>ModelTransferWorker</c> via <see cref="IPeerModelBlobSource"/>.
/// </summary>
internal sealed class IrohBlobPeerModelSource : IPeerModelBlobSource, IDisposable
{
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, LanPeerBlobMatch> _advertised = new(StringComparer.OrdinalIgnoreCase);
    private IrohNodeHost? _providerNode;
    private IrohNodeHost? _clientNode;
    private bool _disposed;

    public void AdvertiseVerifiedBlob(string sha256Hex, string peerName, ReadOnlySpan<byte> data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256Hex);
        ArgumentException.ThrowIfNullOrWhiteSpace(peerName);

        var node = EnsureProviderNode();
        var blake3Hex = node.PutBlob(data);
        var match = new LanPeerBlobMatch(peerName, node.BoundEndpointAddr, blake3Hex, data.Length);
        _advertised[sha256Hex.Trim().ToLowerInvariant()] = match;
    }

    public Task<LanPeerBlobMatch?> TryFindLanPeerWithHashAsync(string sha256Hex, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(sha256Hex))
        {
            return Task.FromResult<LanPeerBlobMatch?>(null);
        }

        _ = _advertised.TryGetValue(sha256Hex.Trim().ToLowerInvariant(), out var match);
        return Task.FromResult(match);
    }

    public async Task<byte[]?> FetchVerifiedBlobAsync(
        LanPeerBlobMatch match,
        string expectedSha256Hex,
        Func<long, long, CancellationToken, Task>? onProgress = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(match);
        ct.ThrowIfCancellationRequested();

        var client = EnsureClientNode();
        var bytes = client.FetchBlob(match.ProviderEndpointAddr, match.Blake3Hex, (int)Math.Max(4096, match.TotalBytes + 1024));
        if (!string.IsNullOrWhiteSpace(expectedSha256Hex))
        {
            var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(actualSha256, expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new CryptographicException($"LAN P2P blob SHA-256 mismatch from '{match.PeerName}'.");
            }
        }

        if (onProgress is not null)
        {
            await onProgress(bytes.LongLength, bytes.LongLength, ct);
        }

        IntoChatTelemetry.MeshP2pBlobBytes.Add(bytes.LongLength, new KeyValuePair<string, object?>("peer", match.PeerName));
        return bytes;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _providerNode?.Dispose();
            _clientNode?.Dispose();
            _providerNode = null;
            _clientNode = null;
        }
    }

    private IrohNodeHost EnsureProviderNode()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _providerNode ??= new IrohNodeHost(string.Empty, "loopback");
        }
    }

    private IrohNodeHost EnsureClientNode()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _clientNode ??= new IrohNodeHost(string.Empty, "loopback");
        }
    }
}
