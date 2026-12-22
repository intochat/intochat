using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using IntoChat.OS.Host.Http;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Host.Custody.PinVault;

public sealed partial class PinVaultReceiverServer
{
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

        return BindUnixSocket(preparedPath, out listener);
    }

    private bool BindUnixSocket(string preparedPath, out Socket? listener)
    {
        listener = null;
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
                await Task.Delay(TimeSpan.FromSeconds(2), _timeProvider, ct).ConfigureAwait(false);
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
            if (!await AcceptSingleUnixClientAsync(listener, ct).ConfigureAwait(false))
            {
                break;
            }
        }
    }

    private async Task<bool> AcceptSingleUnixClientAsync(Socket listener, CancellationToken ct)
    {
        Socket? client = null;
        try
        {
            client = await listener.AcceptAsync(ct).ConfigureAwait(false);
            if (!IsAuthorizedUnixPeer(client)) { client.Dispose(); return true; }
            var stream = new NetworkStream(client, ownsSocket: true);
            client = null;
            _ = HandleAcceptedConnectionBoundedAsync(stream, ct);
            return true;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException && ct.IsCancellationRequested)
        {
            client?.Dispose();
            return false;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            client?.Dispose();
            _logger.LogDebug(ex, "PinVault receiver UDS accept/connection failed.");
            return true;
        }
    }

    [SupportedOSPlatform("windows")]
    private async Task RunWindowsPipeAcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!await AcceptSinglePipeClientAsync(ct).ConfigureAwait(false))
            {
                break;
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private async Task<bool> AcceptSinglePipeClientAsync(CancellationToken ct)
    {
        NamedPipeServerStream? server = null;
        try
        {
            server = CreateOwnerOnlyPipeServer(_endpoint.Address);
            await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
            var accepted = server;
            server = null;
            _ = HandleAcceptedConnectionBoundedAsync(accepted, ct);
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return false; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogDebug(ex, "PinVault receiver pipe connection failed.");
            return true;
        }
        finally
        {
            if (server is not null) { await server.DisposeAsync().ConfigureAwait(false); }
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
}
