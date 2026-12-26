using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

public sealed class BrainRelayStreamAndBlobFacts
{
    private sealed class BlobStubState
    {
        public string? CapturedRecipients { get; set; }
        public string? CapturedShaHeader { get; set; }
        public string? CapturedContentType { get; set; }
    }

    [Fact]
    public async Task BlobUploadAndDownloadSendExpectedHeadersVerifySha256AndHandleUniform404()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = BrainRelayStreamTestKit.NewClock();
        var ciphertext = "opaque-sealed-media-bytes"u8.ToArray();
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(ciphertext));
        var state = new BlobStubState();

        using var http = new HttpClient(new StubHttpHandler((req, token) => HandleBlobRequestAsync(req, ciphertext, expectedSha, clock, state, token)));
        var client = new HttpBrainRelayClient(
            http,
            new Uri("https://relay.example"),
            timeProvider: clock,
            options: new BrainRelayClientOptions
            {
                RecipientsHeaderName = "X-Brain-Recipients",
                ContentSha256HeaderName = "X-Brain-Content-Sha256",
            });
        Assert.IsAssignableFrom<IBrainRelayClient>(client);

        await AssertUploadAndDownloadAsync(client, ciphertext, expectedSha, state, ct);
        await AssertRejectedBlobRequestsAsync(client, ciphertext, expectedSha, ct);
    }

    private static async Task<HttpResponseMessage> HandleBlobRequestAsync(
        HttpRequestMessage req, byte[] ciphertext, string expectedSha, TestClock clock, BlobStubState state, CancellationToken token)
    {
        var path = req.RequestUri?.AbsolutePath;
        if (req.Method == HttpMethod.Post && path == "/circle/v1/brains/blobs")
        {
            return await HandleBlobUploadAsync(req, ciphertext, expectedSha, clock, state, token);
        }
        if (req.Method == HttpMethod.Get && path == "/circle/v1/brains/blobs/blob-abc123")
        {
            return BlobResponse(ciphertext, expectedSha, includeNoSniff: true);
        }
        if (req.Method == HttpMethod.Get && path == "/circle/v1/brains/blobs/tampered-blob")
        {
            return BlobResponse("tampered-bytes"u8.ToArray(), expectedSha, includeNoSniff: false);
        }
        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private static async Task<HttpResponseMessage> HandleBlobUploadAsync(
        HttpRequestMessage req, byte[] ciphertext, string expectedSha, TestClock clock, BlobStubState state, CancellationToken token)
    {
        state.CapturedRecipients = req.Headers.GetValues("X-Brain-Recipients").Single();
        state.CapturedShaHeader = req.Headers.GetValues("X-Brain-Content-Sha256").Single();
        state.CapturedContentType = req.Content?.Headers.ContentType?.MediaType;
        var body = await req.Content!.ReadAsByteArrayAsync(token);
        Assert.Equal(ciphertext, body);
        var json = JsonSerializer.Serialize(new BrainBlobUploadResult("blob-abc123", expectedSha, body.Length, clock.GetUtcNow().AddDays(7)), BrainStreamJsonContext.Default.BrainBlobUploadResult);
        return new HttpResponseMessage(HttpStatusCode.Created) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    private static HttpResponseMessage BlobResponse(byte[] body, string expectedSha, bool includeNoSniff)
    {
        var res = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
        res.Headers.TryAddWithoutValidation("X-Brain-Content-Sha256", expectedSha);
        if (includeNoSniff) { res.Headers.TryAddWithoutValidation("X-Content-Type-Options", "nosniff"); }
        return res;
    }

    private static async Task AssertUploadAndDownloadAsync(HttpBrainRelayClient client, byte[] ciphertext, string expectedSha, BlobStubState state, CancellationToken ct)
    {
        var uploaded = await client.UploadBlobAsync(ciphertext, [new BrainId("bob"), new BrainId("carol")], ct);
        Assert.Equal("blob-abc123", uploaded.BlobId);
        Assert.Equal(expectedSha, uploaded.Sha256);
        Assert.Equal(ciphertext.Length, uploaded.SizeBytes);
        Assert.Equal("bob,carol", state.CapturedRecipients);
        Assert.Equal(expectedSha, state.CapturedShaHeader);
        Assert.Equal("application/octet-stream", state.CapturedContentType);

        var downloaded = await client.DownloadBlobAsync("blob-abc123", expectedSha, ct);
        Assert.NotNull(downloaded);
        Assert.Equal(ciphertext, downloaded!.Ciphertext);
        Assert.Equal(expectedSha, downloaded.Sha256);
    }

    private static async Task AssertRejectedBlobRequestsAsync(HttpBrainRelayClient client, byte[] ciphertext, string expectedSha, CancellationToken ct)
    {
        Assert.Null(await client.DownloadBlobAsync("missing-blob", ct: ct));
        await Assert.ThrowsAsync<CryptographicException>(() => client.DownloadBlobAsync("tampered-blob", expectedSha, ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => client.UploadBlobAsync(ReadOnlyMemory<byte>.Empty, [new BrainId("bob")], ct));
        await Assert.ThrowsAsync<ArgumentException>(() => client.UploadBlobAsync(ciphertext, [new BrainId("bob"), new BrainId("bob")], ct));
        await Assert.ThrowsAsync<ArgumentException>(() => client.DownloadBlobAsync("../escape", ct: ct));
    }

    [Fact]
    public async Task BrainBlobSealerRoundTripsMultiRecipientAndRejectsTamperOrUnauthorizedRecipient()
    {
        var ct = TestContext.Current.CancellationToken;
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        using var carolKeys = BrainKeyPair.Generate();
        using var eveKeys = BrainKeyPair.Generate();

        var plaintext = Encoding.UTF8.GetBytes("voice-note-e2ee-secret-payload-12345");
        var sealedBlob = await BrainBlobSealer.SealAsync(
            new BrainId("alice"),
            new BrainKeyPairSigner(aliceKeys),
            plaintext,
            [(new BrainId("bob"), bobKeys.ExportPublicKeys()), (new BrainId("carol"), carolKeys.ExportPublicKeys())],
            ct);

        Assert.DoesNotContain("voice-note-e2ee-secret-payload-12345", Encoding.UTF8.GetString(sealedBlob), StringComparison.Ordinal);

        var bobPlain = await BrainBlobSealer.UnsealAsync(sealedBlob, new BrainId("bob"), new BrainKeyPairSigner(bobKeys), aliceKeys.ExportPublicKeys(), ct);
        var carolPlain = BrainBlobSealer.Unseal(sealedBlob, new BrainId("carol"), carolKeys, aliceKeys.ExportPublicKeys());
        Assert.Equal(plaintext, bobPlain);
        Assert.Equal(plaintext, carolPlain);

        await AssertTamperAndUnauthorizedRejectedAsync(sealedBlob, aliceKeys, bobKeys, eveKeys, ct);
    }

    private static async Task AssertTamperAndUnauthorizedRejectedAsync(
        byte[] sealedBlob,
        BrainKeyPair aliceKeys,
        BrainKeyPair bobKeys,
        BrainKeyPair eveKeys,
        CancellationToken ct)
    {
        await Assert.ThrowsAsync<CryptographicException>(() =>
            BrainBlobSealer.UnsealAsync(sealedBlob, new BrainId("eve"), new BrainKeyPairSigner(eveKeys), aliceKeys.ExportPublicKeys(), ct).AsTask());

        Assert.Throws<CryptographicException>(() =>
            BrainBlobSealer.Unseal(sealedBlob, new BrainId("bob"), bobKeys, eveKeys.ExportPublicKeys()));

        var tamperedCiphertext = (byte[])sealedBlob.Clone();
        tamperedCiphertext[^1] ^= 0xFF;
        Assert.Throws<CryptographicException>(() =>
            BrainBlobSealer.Unseal(tamperedCiphertext, new BrainId("bob"), bobKeys, aliceKeys.ExportPublicKeys()));

        var tamperedHeader = (byte[])sealedBlob.Clone();
        tamperedHeader[10] ^= 0x01;
        Assert.Throws<CryptographicException>(() =>
            BrainBlobSealer.Unseal(tamperedHeader, new BrainId("bob"), bobKeys, aliceKeys.ExportPublicKeys()));
    }
}
