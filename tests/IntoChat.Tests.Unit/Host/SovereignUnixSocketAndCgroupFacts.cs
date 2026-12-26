using System.Net.Sockets;
using IntoChat.Host.Http;
using IntoChat.Sdk.Identity.Http;

namespace IntoChat.Tests.Unit.Host;

public sealed class SovereignUnixSocketAndCgroupFacts
{
    [Fact]
    public async Task UnixSocketEndpointPreparerUnlinksStaleSocketRefusesLiveListenerAndReadinessProbeAttachesFast()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-uds-unit-");
        try
        {
            var socketPath = Path.Combine(tempDir.FullName, "run", "neurons.sock");

            // 1. Stale file at socketPath (not listening) is safely unlinked.
            Directory.CreateDirectory(Path.GetDirectoryName(socketPath)!);
            await File.WriteAllTextAsync(socketPath, "stale", ct);
            var prepared = UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(socketPath);
            Assert.Equal(Path.GetFullPath(socketPath), prepared);
            Assert.False(File.Exists(prepared));

            // 2. Bind an active Unix Domain Socket listener; probe detects readiness immediately and
            // PrepareDirectoryAndCleanStaleSocket refuses to steal the live listener's socket!
            using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(prepared));
            listener.Listen(8);

            var acceptLoop = Task.Run(async () =>
            {
                try
                {
                    while (!ct.IsCancellationRequested)
                    {
                        using var accepted = await listener.AcceptAsync(ct);
                    }
                }
                catch (OperationCanceledException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
            }, ct);

            var ready = await UnixSocketReadinessProbe.WaitUntilListeningAsync(prepared, TimeSpan.FromSeconds(2), ct);
            Assert.True(ready);
            Assert.True(UnixSocketReadinessProbe.IsListening(prepared));

            var ex = Assert.Throws<IOException>(() => UnixSocketEndpointPreparer.PrepareDirectoryAndCleanStaleSocket(prepared));
            Assert.Contains("already owned by a live listening process", ex.Message, StringComparison.Ordinal);

            listener.Close();
            await acceptLoop;
        }
        finally
        {
            TryDeleteTempDir(tempDir.FullName);
        }
    }

    [Fact]
    public void UnixSocketUriRoundTripsCrossPlatformPaths()
    {
        var tempDir = Directory.CreateTempSubdirectory("intochat-uds-uri-");
        try
        {
            var path = Path.Combine(tempDir.FullName, "worker.sock");
            var uri = UnixSocketReadinessProbe.ToUnixUri(path);
            Assert.StartsWith("unix://", uri, StringComparison.Ordinal);
            Assert.True(UnixSocketReadinessProbe.TryExtractSocketPath(uri, out var extracted));
            Assert.Equal(Path.GetFullPath(path), extracted);
        }
        finally
        {
            TryDeleteTempDir(tempDir.FullName);
        }
    }

    private static void TryDeleteTempDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException) { }
    }
}
