using System.Text;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Transport;

internal readonly record struct IrohSendResult(bool Succeeded, int Tier, double RttMs, byte[] AckPayload);

/// <summary>
/// Safe managed lifecycle wrapper over a native <c>intochat_net</c> Iroh QUIC + BLAKE3 blob node.
/// </summary>
internal sealed class IrohNodeHost : IDisposable
{
    private nint _handle;
    private readonly Lock _gate = new();

    public IrohNodeHost(string ed25519SeedHex = "", string relayUrl = "loopback")
    {
        _handle = IntoChatNetInterop.StartNode(ed25519SeedHex, relayUrl);
        if (_handle == nint.Zero)
        {
            throw new InvalidOperationException("Failed to start native intochat_net Iroh QUIC node.");
        }

        NodeId = ReadString(static (h, buf) => IntoChatNetInterop.GetNodeId(h, buf, buf.Length));
        BoundEndpointAddr = ReadString(static (h, buf) => IntoChatNetInterop.GetBoundAddr(h, buf, buf.Length));
    }

    public string NodeId { get; }

    public string BoundEndpointAddr { get; }

    public IrohSendResult SendWireFrame(string targetAddr, ReadOnlySpan<byte> payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetAddr);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_handle == nint.Zero, this);
            var responseBuf = new byte[4096];
            var tier = IntoChatNetInterop.SendEnvelope(
                _handle,
                targetAddr,
                payload,
                payload.Length,
                responseBuf,
                responseBuf.Length,
                out var respLen,
                out var rttUs);
            if (tier <= 0)
            {
                return new IrohSendResult(false, tier, rttUs / 1000.0, []);
            }

            var ack = respLen > 0 ? responseBuf[..respLen] : [];
            return new IrohSendResult(true, tier, Math.Max(0.01, rttUs / 1000.0), ack);
        }
    }

    public bool TryDequeueInboundFrame(out byte[] frame)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_handle == nint.Zero, this);
            var buf = new byte[1024 * 1024];
            var len = IntoChatNetInterop.RecvEnvelope(_handle, buf, buf.Length);
            if (len > 0)
            {
                frame = buf[..len];
                return true;
            }

            frame = [];
            return false;
        }
    }

    public string PutBlob(ReadOnlySpan<byte> data)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_handle == nint.Zero, this);
            Span<byte> hashBuf = stackalloc byte[64];
            var len = IntoChatNetInterop.PutBlob(_handle, data, data.Length, hashBuf, hashBuf.Length);
            if (len != 64)
            {
                throw new InvalidOperationException($"ic_net_blob_put failed with code {len}.");
            }

            return Encoding.UTF8.GetString(hashBuf);
        }
    }

    public byte[] FetchBlob(string providerAddr, string blake3Hex, int maxBytes = 16 * 1024 * 1024)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_handle == nint.Zero, this);
            var buf = new byte[Math.Max(1024, maxBytes)];
            var len = IntoChatNetInterop.FetchBlob(_handle, providerAddr, blake3Hex, buf, buf.Length);
            if (len < 0)
            {
                throw new InvalidOperationException($"ic_net_blob_fetch failed with code {len}.");
            }

            return buf[..len];
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle != nint.Zero)
            {
                IntoChatNetInterop.StopNode(_handle);
                _handle = nint.Zero;
            }
        }
    }

    private string ReadString(Func<nint, byte[], int> reader)
    {
        var buf = new byte[512];
        var len = reader(_handle, buf);
        return len > 0 ? Encoding.UTF8.GetString(buf, 0, len) : string.Empty;
    }
}
