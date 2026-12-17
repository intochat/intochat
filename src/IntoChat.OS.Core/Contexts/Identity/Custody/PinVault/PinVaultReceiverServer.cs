using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using IntoChat.OS.Host.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed partial class PinVaultReceiverServer : IHostedService, IAsyncDisposable
{
    internal static ReadOnlySpan<byte> FrameMagic => "ICPR1"u8;
    internal const byte AckOk = 0x00;
    internal const byte AckRejected = 0x01;

    private readonly PinnedSecretReceiverVault _vault;
    private readonly PinVaultReceiverEndpointSpec _endpoint;
    private readonly ILogger _logger;
    private readonly Func<Socket, bool>? _unixPeerValidator;
    private readonly bool _retryOnLiveContention;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;
    private Socket? _unixListener;

    public PinVaultReceiverServer(
        PinnedSecretReceiverVault vault,
        PinVaultReceiverEndpointSpec endpoint,
        ILogger<PinVaultReceiverServer>? logger = null,
        Func<Socket, bool>? unixPeerValidator = null,
        bool retryOnLiveContention = true)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        _logger = (ILogger?)logger ?? NullLogger<PinVaultReceiverServer>.Instance;
        _unixPeerValidator = unixPeerValidator;
        _retryOnLiveContention = retryOnLiveContention;
    }

    public PinVaultReceiverEndpointSpec Endpoint => _endpoint;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_cts is not null)
        {
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_endpoint.Kind == PinVaultReceiverTransportKind.UnixDomainSocket)
        {
            if (TryBindUnixListener(out var listener))
            {
                _unixListener = listener;
                _acceptLoop = RunUnixAcceptLoopAsync(listener!, _cts.Token);
            }
            else
            {
                _acceptLoop = WaitAndRunUnixAcceptLoopAsync(_cts.Token);
            }
        }
        else
        {
            _acceptLoop = OperatingSystem.IsWindows()
                ? RunWindowsPipeAcceptLoopAsync(_cts.Token)
                : throw new PlatformNotSupportedException("Windows named pipe transport is only supported on Windows.");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            _unixListener?.Dispose();
        }
        catch (SocketException)
        {
        }

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        if (_endpoint.Kind == PinVaultReceiverTransportKind.UnixDomainSocket && File.Exists(_endpoint.Address))
        {
            try
            {
                File.Delete(_endpoint.Address);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        _cts.Dispose();
        _cts = null;
        _unixListener = null;
        _acceptLoop = null;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private bool TryBindUnixListener(out Socket? listener)
    {
        listener = null;
        string preparedPath;
        try
        {
            preparedPath = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(_endpoint.Address);
        }
        catch (IOException ex) when (_retryOnLiveContention)
        {
            _logger.LogDebug(ex, "PinVault receiver socket '{SocketPath}' is currently owned by a sibling kernel instance; waiting to take over.", _endpoint.Address);
            return false;
        }

        var candidate = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            candidate.Bind(new UnixDomainSocketEndPoint(preparedPath));
            candidate.Listen(16);
            UnixSocketEndpointPreparer.RestrictBoundSocketPermissions(preparedPath);
            listener = candidate;
            return true;
        }
        catch (SocketException ex) when (_retryOnLiveContention)
        {
            candidate.Dispose();
            _logger.LogDebug(ex, "PinVault receiver socket '{SocketPath}' bind contended; retrying.", _endpoint.Address);
            return false;
        }
        catch
        {
            candidate.Dispose();
            throw;
        }
    }

    private async Task WaitAndRunUnixAcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }

            if (TryBindUnixListener(out var listener) && listener is not null)
            {
                _unixListener = listener;
                await RunUnixAcceptLoopAsync(listener, ct).ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task RunUnixAcceptLoopAsync(Socket listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            Socket? client = null;
            try
            {
                client = await listener.AcceptAsync(ct).ConfigureAwait(false);
                if (!IsAuthorizedUnixPeer(client))
                {
                    client.Dispose();
                    continue;
                }

                var stream = new NetworkStream(client, ownsSocket: true);
                client = null;
                _ = HandleAcceptedConnectionBoundedAsync(stream, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                client?.Dispose();
                break;
            }
            catch (ObjectDisposedException) when (ct.IsCancellationRequested)
            {
                client?.Dispose();
                break;
            }
            catch (Exception ex) when (ex is SocketException or IOException)
            {
                client?.Dispose();
                _logger.LogDebug(ex, "PinVault receiver UDS accept/connection failed.");
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private async Task RunWindowsPipeAcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = CreateOwnerOnlyPipeServer(_endpoint.Address);
                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var accepted = server;
                server = null;
                _ = HandleAcceptedConnectionBoundedAsync(accepted, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug(ex, "PinVault receiver pipe connection failed.");
            }
            finally
            {
                if (server is not null)
                {
                    await server.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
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

    internal bool IsAuthorizedUnixPeer(Socket socket)
    {
        if (_unixPeerValidator is not null)
        {
            return _unixPeerValidator(socket);
        }

        if (socket.AddressFamily != AddressFamily.Unix)
        {
            return false;
        }

        if (OperatingSystem.IsLinux())
        {
            return UnixSocketPeerCredentials.TryReadPeerIdentity(socket, out var peer)
                && UnixSocketPeerCredentials.CurrentProcessUserId() is { } currentUid
                && peer.UserId == currentUid;
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsFreeBSD())
        {
            return TryReadBsdPeerUid(socket, out var peerUid) && peerUid == GetEffectiveUidUnix();
        }

        return false;
    }

    private static bool TryReadBsdPeerUid(Socket socket, out uint peerUid)
    {
        peerUid = 0;
        var handle = socket.SafeHandle;
        if (handle.IsInvalid || handle.IsClosed)
        {
            return false;
        }

        var added = false;
        try
        {
            handle.DangerousAddRef(ref added);
            var fd = (int)handle.DangerousGetHandle();
            return GetPeerEidUnix(fd, out peerUid, out _) == 0;
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    [LibraryImport("libc", EntryPoint = "getpeereid", SetLastError = true)]
    private static partial int GetPeerEidUnix(int sockfd, out uint euid, out uint egid);

    [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = false)]
    private static partial uint GetEffectiveUidUnix();

    private async Task HandleConnectionAsync(Stream stream, CancellationToken ct)
    {
        var header = new byte[FrameMagic.Length + 2];
        if (!await ReadExactAsync(stream, header, ct).ConfigureAwait(false))
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        if (!header.AsSpan(0, FrameMagic.Length).SequenceEqual(FrameMagic))
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var nameLen = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(FrameMagic.Length, 2));
        if (nameLen == 0 || nameLen > PinVaultEntryName.MaxLength)
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var nameBytes = new byte[nameLen];
        if (!await ReadExactAsync(stream, nameBytes, ct).ConfigureAwait(false))
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var entryName = Encoding.UTF8.GetString(nameBytes);
        if (!PinVaultEntryName.IsValid(entryName))
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var lenBuf = new byte[4];
        if (!await ReadExactAsync(stream, lenBuf, ct).ConfigureAwait(false))
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var secretLen = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
        if (secretLen <= 0 || secretLen > PinnedSecretReceiverVault.MaxSecretBytes)
        {
            await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
            return;
        }

        var secretBytes = new byte[secretLen];
        try
        {
            if (!await ReadExactAsync(stream, secretBytes, ct).ConfigureAwait(false))
            {
                await WriteAckAsync(stream, AckRejected, ct).ConfigureAwait(false);
                return;
            }

            _vault.StoreSecret(entryName, secretBytes);
            await WriteAckAsync(stream, AckOk, ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretBytes);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static NamedPipeServerStream CreateOwnerOnlyPipeServer(string pipeName)
    {
        var currentUser = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Current Windows user SID is unavailable for owner-only PinVault pipe ACL.");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 4096,
            outBufferSize: 256,
            security);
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

    private static async Task WriteAckAsync(Stream stream, byte ack, CancellationToken ct)
    {
        try
        {
            await stream.WriteAsync(new[] { ack }, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
    }
}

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

        var secretBytes = await ReadSecretBoundedAsync(stdin, ct).ConfigureAwait(false);
        try
        {
            if (secretBytes.Length == 0)
            {
                throw new InvalidOperationException("No secret bytes provided on stdin.");
            }

            await SendFrameAsync(entryName, secretBytes, endpoint, ct).ConfigureAwait(false);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(secretBytes);
        }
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

    private static async Task<byte[]> ReadSecretBoundedAsync(Stream stdin, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            var total = 0;
            while (true)
            {
                var read = await stdin.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > PinnedSecretReceiverVault.MaxSecretBytes)
                {
                    throw new InvalidOperationException($"Secret exceeds maximum {PinnedSecretReceiverVault.MaxSecretBytes} bytes.");
                }

                ms.Write(chunk, 0, read);
            }

            return ms.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(chunk);
            if (ms.TryGetBuffer(out var seg) && seg.Array is not null)
            {
                CryptographicOperations.ZeroMemory(seg.Array);
            }
        }
    }
}
