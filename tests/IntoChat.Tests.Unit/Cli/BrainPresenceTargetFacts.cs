using System.Net.Http.Headers;
using System.Security.Cryptography;
using IntoChat.Boot.Contracts;
using IntoChat.Client;
using IntoChat.Sdk.Cloud.Boot;
using IntoChat.Sdk.Sandbox;

namespace IntoChat.Tests.Unit.Cli;

[CollectionDefinition(nameof(BrainPresenceTargetFacts), DisableParallelization = true)]
public sealed class BrainPresenceTargetCollection;

// Brain reads its proof from the process environment, so this fact sets the kernel's home variable process-wide and runs alone.
[Collection(nameof(BrainPresenceTargetFacts))]
public sealed class BrainPresenceTargetFacts
{
    [Fact]
    public async Task ARemoteBrain_DiscoversNoProof_WhileALocalOneDoes()
    {
        var home = Path.Combine(Path.GetTempPath(), "intochat-brain-presence-" + Guid.NewGuid().ToString("N"));
        var variable = CliProof.Variable(PresenceFile.HomeKey);
        var previous = Environment.GetEnvironmentVariable(variable);
        try
        {
            var path = PresenceFile.Under(home);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(PresenceProof.SecretByteCount));
            var expectedToken = PresenceFile.ReadToken(path);
            Assert.False(string.IsNullOrWhiteSpace(expectedToken));
            Environment.SetEnvironmentVariable(variable, home);

            // A discovered token aimed at another machine would be refused by NeuronsEdge; the remote Brain discovers none.
            Assert.Throws<ArgumentException>(() => new Brain("facts", new Uri("https://os.example"), "owner",
                CliProof.From(name => name == variable ? home : null, new Uri(CliProof.DefaultBase))));

            var remoteHandler = new HeaderCapturingHandler();
            using var remote = new Brain("facts", new Uri("https://os.example"), "owner", handler: remoteHandler);
            await SendProbeCallAsync(remote);
            Assert.NotNull(remoteHandler.CapturedHeaders);
            Assert.False(remoteHandler.CapturedHeaders.Contains(PresenceProof.HeaderName));

            var localHandler = new HeaderCapturingHandler();
            using var local = new Brain("facts", new Uri("http://127.0.0.1:9"), "owner", handler: localHandler);
            await SendProbeCallAsync(local);
            Assert.NotNull(localHandler.CapturedHeaders);
            Assert.True(localHandler.CapturedHeaders.TryGetValues(PresenceProof.HeaderName, out var proofValues));
            Assert.Equal(expectedToken, Assert.Single(proofValues));
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, previous);
            if (Directory.Exists(home)) { Directory.Delete(home, recursive: true); }
        }
    }

    private static async Task SendProbeCallAsync(Brain brain)
    {
        var cursor = brain.Get<IScriptCursor>("facts");
        try
        {
            await cursor.Ack(1, ["probe"], null);
        }
        catch (Exception ex) when (ContainsSentinel(ex))
        {
            // Expected: HeaderCapturingHandler aborts before opening a socket.
        }
    }

    private static bool ContainsSentinel(Exception? ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is RequestCapturedException)
            {
                return true;
            }
        }

        return false;
    }

    private sealed class RequestCapturedException() : Exception("Request headers captured.");

    private sealed class HeaderCapturingHandler : HttpMessageHandler
    {
        public HttpRequestHeaders? CapturedHeaders { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CapturedHeaders = request.Headers;
            throw new RequestCapturedException();
        }
    }
}
