// os-only: Linux SO_PEERCRED peer UID/PID attestation and Kestrel Unix Domain Socket connection features.
using System.Net.Sockets;
using System.Runtime.InteropServices;
using DigitalBrain.Capabilities.Storage.Confinement;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;

namespace IntoChat.OS.Host.Http;

public readonly record struct UnixPeerIdentity(int ProcessId, uint UserId, uint GroupId);

public interface IUnixPeerIdentityFeature
{
    UnixPeerIdentity? Peer { get; }
    bool IsUnixDomainSocket { get; }
}

internal sealed class UnixPeerIdentityFeature(UnixPeerIdentity? peer, bool isUnixDomainSocket) : IUnixPeerIdentityFeature
{
    public UnixPeerIdentity? Peer { get; } = peer;
    public bool IsUnixDomainSocket { get; } = isUnixDomainSocket;
}

public static partial class UnixSocketPeerCredentials
{
    private const int SolSocketLinux = 1;
    private const int SoPeerCredLinux = 17;

    [StructLayout(LayoutKind.Sequential)]
    private struct LinuxUcred
    {
        public int Pid;
        public uint Uid;
        public uint Gid;
    }

    [LibraryImport("libc", EntryPoint = "getsockopt", SetLastError = true)]
    private static partial int GetSockOptLinux(int sockfd, int level, int optname, ref LinuxUcred optval, ref int optlen);

    [LibraryImport("libc", EntryPoint = "geteuid", SetLastError = false)]
    private static partial uint GetEffectiveUidLinux();

    public static uint? CurrentProcessUserId()
        => OperatingSystem.IsLinux() ? GetEffectiveUidLinux() : null;

    public static bool TryReadPeerIdentity(Socket socket, out UnixPeerIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(socket);
        identity = default;

        if (!OperatingSystem.IsLinux() || socket.AddressFamily != AddressFamily.Unix)
        {
            return false;
        }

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
            var cred = default(LinuxUcred);
            var len = Marshal.SizeOf<LinuxUcred>();
            if (GetSockOptLinux(fd, SolSocketLinux, SoPeerCredLinux, ref cred, ref len) != 0
                || len < Marshal.SizeOf<LinuxUcred>())
            {
                return false;
            }

            identity = new UnixPeerIdentity(cred.Pid, cred.Uid, cred.Gid);
            return true;
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }

    public static void UseUnixPeerCredentialAttestation(
        this IConnectionBuilder builder,
        IReadOnlyCollection<uint>? allowedUserIds = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        HashSet<uint>? allowed = null;
        if (allowedUserIds is { Count: > 0 })
        {
            allowed = [.. allowedUserIds];
        }
        else if (OperatingSystem.IsLinux())
        {
            var euid = GetEffectiveUidLinux();
            allowed = [0u, euid];
        }

        builder.Use(next => async connection =>
        {
            UnixPeerIdentity? peer = null;
            var socketFeature = connection.Features.Get<IConnectionSocketFeature>();
            if (socketFeature?.Socket is { AddressFamily: AddressFamily.Unix } socket
                && TryReadPeerIdentity(socket, out var attested))
            {
                peer = attested;
            }

            if (OperatingSystem.IsLinux() && allowed is not null)
            {
                if (peer is null || !allowed.Contains(peer.Value.UserId))
                {
                    connection.Abort(new ConnectionAbortedException(
                        "Connection aborted: Unix Domain Socket SO_PEERCRED UID is not authorized for the Sovereign OS surface."));
                    return;
                }
            }

            connection.Features.Set<IUnixPeerIdentityFeature>(new UnixPeerIdentityFeature(peer, isUnixDomainSocket: true));
            await next(connection).ConfigureAwait(false);
        });
    }
}

public static class UnixSocketEndpointPreparer
{
    /// <summary>
    /// Validates that <paramref name="socketPath"/> is a canonical rooted path without traversal, creates its parent
    /// directory with owner-only (<c>0700</c>) permissions, refuses to overwrite a socket with a live listener, and
    /// unlinks stale leftover socket files cleanly.
    /// </summary>
    public static string PrepareDirectoryAndCleanStaleSocket(string socketPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        if (!Path.IsPathFullyQualified(socketPath))
        {
            throw new ArgumentException($"Unix Domain Socket path '{socketPath}' must be fully qualified.", nameof(socketPath));
        }

        var normalized = Path.GetFullPath(socketPath);
        var fileName = Path.GetFileName(normalized);
        var parentDir = Path.GetDirectoryName(normalized)
            ?? throw new ArgumentException($"Unix Domain Socket path '{socketPath}' must have a parent directory.", nameof(socketPath));

        if (!PathConfinement.TryNormalizeRelative(fileName, out var cleanName) || cleanName.Contains('/', StringComparison.Ordinal))
        {
            throw new ArgumentException($"Invalid Unix Domain Socket filename '{fileName}'.", nameof(socketPath));
        }

        var confinedPath = PathConfinement.ResolveUnder(parentDir, cleanName, refuseLinks: false);
        var fileInfo = new FileInfo(confinedPath);
        if (fileInfo.LinkTarget is not null)
        {
            throw new ConfinementDenied(ConfinementReason.LinkEscape);
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(parentDir);
        }
        else
        {
            const UnixFileMode ownerDir = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            Directory.CreateDirectory(parentDir, ownerDir);
            File.SetUnixFileMode(parentDir, ownerDir);
        }

        if (File.Exists(confinedPath))
        {
            if (UnixSocketReadinessProbe.IsListening(confinedPath))
            {
                throw new IOException($"Unix Domain Socket '{confinedPath}' is already owned by a live listening process.");
            }

            File.Delete(confinedPath);
        }

        return confinedPath;
    }

    public static void RestrictBoundSocketPermissions(string socketPath, UnixFileMode? unixMode = null)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(socketPath) || !File.Exists(socketPath))
        {
            return;
        }

        File.SetUnixFileMode(socketPath, unixMode ?? (UnixFileMode.UserRead | UnixFileMode.UserWrite));
    }
}
