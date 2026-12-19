using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace IntoChat.OS.Host.Custody.PinVault;

public static class PinVaultReceiverClient
{
    public static async Task SendFromStreamAsync(
        string entryName,
        Stream stdin,
        PinVaultReceiverEndpointSpec endpoint,
        CancellationToken ct)
    {
        if (!PinVaultEntryName.IsValid(entryName))
        {
            throw new ArgumentException("PinVault entry name must match [A-Za-z0-9._-]+ and not start with '.'.", nameof(entryName));
        }

        ArgumentNullException.ThrowIfNull(stdin);
        ArgumentNullException.ThrowIfNull(endpoint);

        var secretBytes = await CustodyEnvelopeWrapper.ReadBoundedAsync(
            stdin, PinnedSecretRamStore.MaxSecretBytes,
            static () => new InvalidOperationException($"Secret exceeds maximum {PinnedSecretRamStore.MaxSecretBytes} bytes."),
            ct).ConfigureAwait(false);
        try
        {
            if (secretBytes.Length == 0) { throw new InvalidOperationException("No secret bytes provided on stdin."); }
            await SendFrameAsync(entryName, secretBytes, endpoint, ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(secretBytes); }
    }

    internal static async Task SendFrameAsync(
        string entryName,
        byte[] secretBytes,
        PinVaultReceiverEndpointSpec endpoint,
        CancellationToken ct)
    {
        if (endpoint.Kind == PinVaultReceiverTransportKind.UnixDomainSocket)
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(endpoint.Address), ct).ConfigureAwait(false);
            await using var stream = new NetworkStream(socket, ownsSocket: false);
            await WriteAndAwaitAckAsync(stream, entryName, secretBytes, ct).ConfigureAwait(false);
            return;
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows named pipe transport is only supported on Windows.");
        }

        await SendWindowsPipeAsync(endpoint.Address, entryName, secretBytes, ct).ConfigureAwait(false);
    }

    [SupportedOSPlatform("windows")]
    private static async Task SendWindowsPipeAsync(
        string pipeName,
        string entryName,
        byte[] secretBytes,
        CancellationToken ct)
    {
        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await client.ConnectAsync(5000, ct).ConfigureAwait(false);
        await WriteAndAwaitAckAsync(client, entryName, secretBytes, ct).ConfigureAwait(false);
    }

    private static async Task WriteAndAwaitAckAsync(
        Stream stream,
        string entryName,
        byte[] secretBytes,
        CancellationToken ct)
    {
        var nameBytes = Encoding.UTF8.GetBytes(entryName);
        var header = new byte[PinVaultReceiverServer.FrameMagic.Length + 2 + nameBytes.Length + 4];
        PinVaultReceiverServer.FrameMagic.CopyTo(header.AsSpan(0, PinVaultReceiverServer.FrameMagic.Length));
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(PinVaultReceiverServer.FrameMagic.Length, 2), (ushort)nameBytes.Length);
        nameBytes.CopyTo(header.AsSpan(PinVaultReceiverServer.FrameMagic.Length + 2));
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(PinVaultReceiverServer.FrameMagic.Length + 2 + nameBytes.Length, 4), secretBytes.Length);

        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(secretBytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var ack = new byte[1];
        var read = await stream.ReadAsync(ack, ct).ConfigureAwait(false);
        if (read != 1 || ack[0] != PinVaultReceiverServer.AckOk)
        {
            throw new InvalidOperationException("PinVault receiver rejected the secret delivery.");
        }
    }
}
