using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace IntoChat.Tests.E2E.Support;

internal static class PortBindRetry
{
    public const int DefaultMaxAttempts = 5;

    public static async Task<int> StartDockerWithPortRetryAsync(
        string containerName,
        Func<int, string> buildDockerArgs,
        Func<string, CancellationToken, Task> runDockerAsync,
        Func<string, Task> tryStopContainerAsync,
        CancellationToken ct,
        int maxAttempts = DefaultMaxAttempts)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        Exception? lastBindError = null;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            var port = ProbeEphemeralLoopbackPort();
            try
            {
                await runDockerAsync(buildDockerArgs(port), ct).ConfigureAwait(false);
                return port;
            }
            catch (InvalidOperationException ex) when (attempt < maxAttempts && IsPortBindConflict(ex))
            {
                lastBindError = ex;
                await tryStopContainerAsync(containerName).ConfigureAwait(false);
            }
        }

        throw lastBindError ?? new InvalidOperationException($"Failed to bind a loopback port for Docker container '{containerName}' after {maxAttempts} attempts.");
    }

    internal static bool IsPortBindConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
            {
                return true;
            }

            if (current.Message.Contains("port is already allocated", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("address already in use", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("bind: address already in use", StringComparison.OrdinalIgnoreCase)
                || current.Message.Contains("Ports are not available", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static int ProbeEphemeralLoopbackPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
