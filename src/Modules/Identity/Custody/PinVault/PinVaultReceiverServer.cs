using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed partial class PinVaultReceiverServer : IHostedService, IAsyncDisposable
{
    internal static ReadOnlySpan<byte> FrameMagic => "ICPR1"u8;
    internal const byte AckOk = 0x00;
    internal const byte AckRejected = 0x01;

    private readonly IPinnedSecretStore _vault;
    private readonly PinVaultReceiverEndpointSpec _endpoint;
    private readonly ILogger _logger;
    private readonly Func<Socket, bool>? _unixPeerValidator;
    private readonly bool _retryOnLiveContention;
    private readonly TimeProvider _timeProvider;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private Socket? _unixListener;

    public PinVaultReceiverServer(
        IPinnedSecretStore vault,
        PinVaultReceiverEndpointSpec endpoint,
        ILogger<PinVaultReceiverServer>? logger = null,
        Func<Socket, bool>? unixPeerValidator = null,
        bool retryOnLiveContention = true,
        TimeProvider? timeProvider = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _logger = (ILogger?)logger ?? NullLogger<PinVaultReceiverServer>.Instance;
        _unixPeerValidator = unixPeerValidator;
        _retryOnLiveContention = retryOnLiveContention;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public PinVaultReceiverEndpointSpec Endpoint => _endpoint;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acceptLoop = StartAcceptLoop(_cts.Token);
        return Task.CompletedTask;
    }

    private Task StartAcceptLoop(CancellationToken ct)
    {
        if (_endpoint.Kind == PinVaultReceiverTransportKind.UnixDomainSocket)
        {
            if (TryBindUnixListener(out var listener))
            {
                _unixListener = listener;
                return RunUnixAcceptLoopAsync(listener!, ct);
            }

            return WaitAndRunUnixAcceptLoopAsync(ct);
        }

        return OperatingSystem.IsWindows()
            ? RunWindowsPipeAcceptLoopAsync(ct)
            : throw new PlatformNotSupportedException("Windows named pipe transport is only supported on Windows.");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        DisposeListenerQuietly();
        await AwaitAcceptLoopQuietly(cancellationToken).ConfigureAwait(false);
        DeleteUnixSocketFileQuietly();

        _cts.Dispose();
        _cts = null;
        _unixListener = null;
        _acceptLoop = null;
    }

    private void DisposeListenerQuietly()
    {
        try
        {
            _unixListener?.Dispose();
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "Ignoring socket disposal error on PinVault receiver stop.");
        }
    }

    private async Task AwaitAcceptLoopQuietly(CancellationToken cancellationToken)
    {
        if (_acceptLoop is null)
        {
            return;
        }

        try
        {
            await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogDebug(ex, "PinVault receiver accept loop canceled on stop.");
        }
    }

    private void DeleteUnixSocketFileQuietly()
    {
        if (_endpoint.Kind != PinVaultReceiverTransportKind.UnixDomainSocket || !File.Exists(_endpoint.Address))
        {
            return;
        }

        try
        {
            File.Delete(_endpoint.Address);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "Ignoring socket file cleanup error for '{SocketPath}'.", _endpoint.Address);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private async Task HandleAcceptedConnectionBoundedAsync(Stream stream, CancellationToken ct)
    {
        await using (stream.ConfigureAwait(false))
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await HandleConnectionAsync(stream, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                _logger.LogDebug("PinVault receiver connection timed out after 5s.");
            }
            catch (Exception ex) when (ex is SocketException or IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "PinVault receiver connection failed.");
            }
        }
    }

    private async Task HandleConnectionAsync(Stream stream, CancellationToken ct)
    {
        var entryName = await ReadValidatedEntryNameAsync(stream, ct).ConfigureAwait(false);
        if (entryName is null) { await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false); return; }

        var lenBuf = new byte[4];
        if (!await ReadExactAsync(stream, lenBuf, ct).ConfigureAwait(false)) { await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false); return; }

        var secretLen = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
        if (secretLen <= 0 || secretLen > PinnedSecretRamStore.MaxSecretBytes) { await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false); return; }

        await ReceiveAndStoreSecretAsync(stream, entryName, secretLen, ct).ConfigureAwait(false);
    }

    private async Task<string?> ReadValidatedEntryNameAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[FrameMagic.Length + 2];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false) || !header.AsSpan(0, FrameMagic.Length).SequenceEqual(FrameMagic)) { return null; }

        var nameLen = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(FrameMagic.Length, 2));
        if (nameLen == 0 || nameLen > PinVaultEntryName.MaxLength) { return null; }

        var nameBytes = new byte[nameLen];
        if (!await ReadExactAsync(stream, nameBytes, ct).ConfigureAwait(false)) { return null; }

        var entryName = Encoding.UTF8.GetString(nameBytes);
        return PinVaultEntryName.IsValid(entryName) ? entryName : null;
    }

    private async Task ReceiveAndStoreSecretAsync(Stream stream, string entryName, int secretLen, CancellationToken ct)
    {
        var secretBytes = new byte[secretLen];
        try
        {
            if (!await ReadExactAsync(stream, secretBytes, ct).ConfigureAwait(false)) { await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false); return; }
            _vault.StoreSecret(entryName, secretBytes);
            await WriteAckAsync(stream, AckOk, ct).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(secretBytes); }
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    private async Task WriteAckAsync(Stream stream, byte ack, CancellationToken ct)
    {
        try
        {
            await stream.WriteAsync(new[] { ack }, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            _logger.LogDebug(ex, "PinVault receiver failed writing ack.");
        }
    }
}
