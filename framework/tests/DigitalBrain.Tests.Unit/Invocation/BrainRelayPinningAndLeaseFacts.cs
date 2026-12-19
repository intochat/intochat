using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class BrainRelayPinningAndLeaseFacts
{
    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request, cancellationToken);
    }

    private sealed class RelayStubState
    {
        public bool TamperMode { get; set; }
        public string? AckedPath { get; set; }
        public string? AckedLeaseId { get; set; }
    }

    [Fact]
    public async Task ImmutableKeyPinningRejectsSilentKeyChangeAndAcceptsSignedRotationProof()
    {
        var ct = TestContext.Current.CancellationToken;
        var bobBrain = new BrainId("bob");
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        using var bobOldKeys = BrainKeyPair.Generate();
        using var bobNewKeys = BrainKeyPair.Generate();
        using var attackerKeys = BrainKeyPair.Generate();

        var directory = new InMemoryPinnedBrainKeyDirectory();
        await directory.PinAsync(bobBrain, bobOldKeys.ExportPublicKeys(), ct);
        await directory.PinAsync(bobBrain, bobOldKeys.ExportPublicKeys(), ct);
        await Assert.ThrowsAsync<CryptographicException>(() => directory.PinAsync(bobBrain, bobNewKeys.ExportPublicKeys(), ct).AsTask());

        var forgedProof = BrainKeyRotationSigner.Sign(bobBrain, attackerKeys, bobNewKeys.ExportPublicKeys(), now);
        await Assert.ThrowsAsync<CryptographicException>(() => directory.RotateAsync(forgedProof, ct).AsTask());
        Assert.True((await directory.GetPinnedKeysAsync(bobBrain, ct))!.Matches(bobOldKeys.ExportPublicKeys()));

        var validProof = BrainKeyRotationSigner.Sign(bobBrain, bobOldKeys, bobNewKeys.ExportPublicKeys(), now);
        await directory.RotateAsync(validProof, ct);
        Assert.True((await directory.GetPinnedKeysAsync(bobBrain, ct))!.Matches(bobNewKeys.ExportPublicKeys()));

        using var aliceKeys = BrainKeyPair.Generate();
        await using var aliceOS = TestOS.Local();
        var receiver = new BrainEnvelopeReceiver(b => b == new BrainId("alice"), new BrainKeyPairSigner(aliceKeys), directory.GetPinnedKeysAsync, aliceOS.Edge, (t, c, tok) => aliceOS.InvokeLocalAsync(t, c, tok));
        var oldKeyEnvelope = BrainEnvelopeSealer.Seal(bobBrain, new BrainId("alice"), "msg-old-key", "{}"u8, bobOldKeys, aliceKeys.ExportPublicKeys());
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(oldKeyEnvelope, ct));
    }

    [Fact]
    public async Task HttpBrainRelayClientVerifiesFriendCodeBundleAndAcksOneWayLeasedEnvelopes()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var clock = new BrainRelaySecurityFacts.FixedTimeProvider(now);
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        using var mitmKeys = BrainKeyPair.Generate();
        var codeHash = FriendCodeBundleSigner.ComputeCodeHash("JOIN-1234");
        var honestBundle = FriendCodeBundleSigner.Sign(codeHash, new BrainId("alice"), aliceKeys, now.AddHours(24), "https://relay.example");
        var oneWayEnvelope = SealOneWayEnvelope(bobKeys, aliceKeys, now);
        var state = new RelayStubState();

        using var handler = new StubHttpMessageHandler((req, _) => HandleFriendAndLeaseRequest(req, codeHash, honestBundle, mitmKeys, oneWayEnvelope, state));
        using var http = new HttpClient(handler);
        var client = new HttpBrainRelayClient(http, new Uri("https://relay.example"), timeProvider: clock);

        await AssertFriendCodeClientOperationsAsync(client, honestBundle, codeHash, aliceKeys, bobKeys, now, state, ct);
        await AssertLeasedOneWayPollAndAckAsync(client, aliceKeys, bobKeys, clock, state, ct);
    }

    private static BrainEnvelope SealOneWayEnvelope(BrainKeyPair bobKeys, BrainKeyPair aliceKeys, DateTimeOffset now)
    {
        var oneWayRequest = new RemoteInvocationRequest(
            new NeuronId(new BrainId("alice"), "facts.transport.note", "n1"),
            new RuntimeInvocation(string.Empty, "facts.transport.note", "alice/facts.transport.note/n1", nameof(IRemoteSecretNote.Write), [JsonSerializer.SerializeToElement("hi", RuntimeProtocol.Json)]),
            "bob",
            "bob",
            new BrainId("bob"),
            OneWay: true);
        return BrainEnvelopeSealer.Seal(new BrainId("bob"), new BrainId("alice"), "msg-oneway-ack-1", JsonSerializer.SerializeToUtf8Bytes(oneWayRequest, RuntimeProtocol.Json), bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: now, oneWay: true);
    }

    private static Task<HttpResponseMessage> HandleFriendAndLeaseRequest(
        HttpRequestMessage request,
        string codeHash,
        FriendCodeBundle honestBundle,
        BrainKeyPair mitmKeys,
        BrainEnvelope oneWayEnvelope,
        RelayStubState state)
    {
        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/circle/v1/friends/codes")
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/circle/v1/friends/codes/resolve")
        {
            var returned = new ResolveFriendCodeResponse(honestBundle.BrainId, state.TamperMode ? mitmKeys.ExportPublicKeys().SigningKey : honestBundle.SigningPublicKey, honestBundle.ExchangePublicKey, honestBundle.SelfSignature, honestBundle.RelayOrigin, honestBundle.ExpiresAt);
            var json = JsonSerializer.Serialize(returned, RuntimeJsonContext.Default.ResolveFriendCodeResponse);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }

        if (request.Method == HttpMethod.Delete && request.RequestUri?.AbsolutePath == $"/circle/v1/friends/codes/{codeHash}")
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }

        return HandleNextAndAckRequest(request, oneWayEnvelope, state);
    }

    private static Task<HttpResponseMessage> HandleNextAndAckRequest(HttpRequestMessage request, BrainEnvelope oneWayEnvelope, RelayStubState state)
    {
        if (request.Method == HttpMethod.Get && request.RequestUri?.AbsolutePath == "/circle/v1/brains/next")
        {
            var json = JsonSerializer.Serialize(oneWayEnvelope, RuntimeJsonContext.Default.BrainEnvelope);
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            resp.Headers.TryAddWithoutValidation("X-Brain-Lease-Id", "lease-42");
            return Task.FromResult(resp);
        }

        if (request.Method == HttpMethod.Post && request.RequestUri?.AbsolutePath == "/circle/v1/brains/ack/msg-oneway-ack-1")
        {
            state.AckedPath = request.RequestUri.AbsolutePath;
            state.AckedLeaseId = request.Headers.TryGetValues("X-Brain-Lease-Id", out var vals) ? vals.FirstOrDefault() : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static async Task AssertFriendCodeClientOperationsAsync(
        HttpBrainRelayClient client,
        FriendCodeBundle honestBundle,
        string codeHash,
        BrainKeyPair aliceKeys,
        BrainKeyPair bobKeys,
        DateTimeOffset now,
        RelayStubState state,
        CancellationToken ct)
    {
        await client.PublishFriendCodeAsync(honestBundle, ct);
        await Assert.ThrowsAsync<ArgumentException>(() => client.ResolveFriendCodeAsync("JOIN-1234", ct));
        await Assert.ThrowsAsync<ArgumentException>(() => client.RevokeFriendCodeAsync("JOIN-1234", ct));

        var nonOneWay = BrainEnvelopeSealer.Seal(new BrainId("bob"), new BrainId("alice"), "msg-not-oneway", "{}"u8, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: now, oneWay: false);
        await Assert.ThrowsAsync<ArgumentException>(() => client.SendOneWayAsync(nonOneWay, ct));

        var resolved = await client.ResolveFriendCodeAsync(codeHash, ct);
        Assert.NotNull(resolved);
        Assert.Equal("alice", resolved!.BrainId.Value);
        Assert.True(resolved.ToPublicKeys().Matches(aliceKeys.ExportPublicKeys()));

        state.TamperMode = true;
        await Assert.ThrowsAsync<CryptographicException>(() => client.ResolveFriendCodeAsync(codeHash, ct));
        await client.RevokeFriendCodeAsync(codeHash, ct);
    }

    private static async Task AssertLeasedOneWayPollAndAckAsync(
        HttpBrainRelayClient client,
        BrainKeyPair aliceKeys,
        BrainKeyPair bobKeys,
        TimeProvider clock,
        RelayStubState state,
        CancellationToken ct)
    {
        await using var aliceOS = TestOS.Local();
        aliceOS.Register<RemoteSecretNoteNeuron>();
        var receiver = new BrainEnvelopeReceiver(new BrainId("alice"), aliceKeys, b => b == new BrainId("bob") ? bobKeys.ExportPublicKeys() : null, aliceOS.Edge, (t, c, tok) => aliceOS.InvokeLocalAsync(t, c, tok), (t, c) => aliceOS.PostLocalAsync(t, c), clock: clock);

        Assert.True(await client.PollOnceAsync(receiver, ct));
        Assert.Equal("/circle/v1/brains/ack/msg-oneway-ack-1", state.AckedPath);
        Assert.Equal("lease-42", state.AckedLeaseId);
    }
}
