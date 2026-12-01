using System.Net;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Runtime.Orleans;
using DigitalBrain.Testing;
using IntoChat.OS.Kernel.Platform;
using IntoChat.OS.Modules.Devices.Link;
using IntoChat.OS.Modules.Integrations;
using Microsoft.Extensions.Time.Testing;

namespace IntoChat.OS.Modules.Devices.Tests.Unit.Link;

// The desktop side of the cloud's revoke route: only a 2xx carrying {"revoked":true} is a revocation; a {"revoked":false}, a refusal
// or an answer it cannot read leaves the grant pending.
public sealed class CloudIntegrationBrokerRevokeFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(200, """{"revoked":true}""", true)]
    [InlineData(200, """{"revoked":false}""", false)]
    [InlineData(200, "{}", false)]
    [InlineData(502, """{"revoked":true}""", false)]
    [InlineData(403, "", false)]
    public async Task OnlyARevokedAnswerIsARevocation(int status, string body, bool revoked)
    {
        using var root = new TempDirectory("intochat-broker-revoke-");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        var credentials = new DeviceCredentials(new PlaintextProtector(), Path.Combine(root.Path, "devices", "link.bin"));
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await credentials.Write(new LinkSecrets(new Uri("https://cloud.test/"), "cred-1", "device-access-token", clock.GetUtcNow().AddHours(1),
            "device-refresh-token", clock.GetUtcNow().AddDays(30), key.ExportPkcs8PrivateKey()), Ct);
        using var handler = new Answering((HttpStatusCode)status, body);
        using var http = new HttpClient(handler);
        var broker = new CloudIntegrationBroker(new CloudClient(http, credentials, clock), credentials);

        Assert.Equal(revoked, await broker.RevokeTokenAsync("linear", new BrokerTokenRevokeRequest("refresh-token", "refresh_token"), Ct));
        var (path, sent) = Assert.Single(handler.Requests);
        Assert.Equal(BrokerRoutes.TokenRevoke("linear"), path);
        Assert.Equal("""{"token":"refresh-token","tokenTypeHint":"refresh_token"}""", sent);
    }

    private sealed class Answering(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public List<(string Path, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.RequestUri!.AbsolutePath, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class PlaintextProtector : IMachineKeyProtector
    {
        public byte[] Protect(byte[] plaintext) => [.. plaintext];
        public byte[] Unprotect(byte[] ciphertext) => [.. ciphertext];
    }
}
