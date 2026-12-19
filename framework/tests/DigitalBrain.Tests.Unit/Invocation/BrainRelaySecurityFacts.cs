using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Invocation;
using DigitalBrain.Testing;

namespace DigitalBrain.Tests.Unit.Invocation;

public sealed class BrainRelaySecurityFacts
{
    internal sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    private sealed class SingleServiceProvider(Type serviceType, object instance) : IServiceProvider
    {
        public object? GetService(Type requested) => requested == serviceType ? instance : null;
    }

    [Fact]
    public void FriendCodeBundleSelfSignatureVerifiesAndRejectsTamperingAndNonP256Curves()
    {
        using var aliceKeys = BrainKeyPair.Generate();
        using var attackerKeys = BrainKeyPair.Generate();
        var now = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var expiresAt = now.AddHours(24);
        var codeHash = FriendCodeBundleSigner.ComputeCodeHash("ABCD-EFGH");

        var bundle = FriendCodeBundleSigner.Sign(codeHash, new BrainId("alice"), aliceKeys, expiresAt, "https://cloud.example");
        var canonical = FriendCodeBundleSigner.BuildCanonicalBytes(bundle.CodeHash, bundle.BrainId, bundle.SigningPublicKey, bundle.ExchangePublicKey, expiresAt, bundle.RelayOrigin);
        Assert.Contains("DigitalBrain.FriendCode.v1", Encoding.UTF8.GetString(canonical), StringComparison.Ordinal);

        Assert.True(FriendCodeBundleSigner.Verify(bundle, now));
        Assert.True(FriendCodeBundleSigner.Verify(bundle, now.AddHours(12)));
        Assert.False(FriendCodeBundleSigner.Verify(bundle, expiresAt));
        Assert.False(FriendCodeBundleSigner.Verify(bundle, expiresAt.AddSeconds(1)));
        Assert.False(FriendCodeBundleSigner.Verify(FriendCodeBundleSigner.Sign(codeHash, new BrainId("alice"), aliceKeys, now.AddHours(25), "https://cloud.example"), now));

        AssertFriendCodeTamperingRejected(bundle, attackerKeys, now);
        AssertNonP256CurvesRejected(codeHash, expiresAt, now);
    }

    private static void AssertFriendCodeTamperingRejected(FriendCodeBundle bundle, BrainKeyPair attackerKeys, DateTimeOffset now)
    {
        var otherHash = FriendCodeBundleSigner.ComputeCodeHash("XXXX-YYYY");
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { CodeHash = otherHash }, now));
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { BrainId = new BrainId("mallory") }, now));
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { SigningPublicKey = attackerKeys.ExportPublicKeys().SigningKey }, now));
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { ExchangePublicKey = attackerKeys.ExportPublicKeys().ExchangeKey }, now));
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { RelayOrigin = "https://evil.example" }, now));
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { ExpiresAt = now.AddHours(12) }, now));

        var badSig = (byte[])bundle.SelfSignature.Clone();
        badSig[0] ^= 0xFF;
        Assert.False(FriendCodeBundleSigner.Verify(bundle with { SelfSignature = badSig }, now));
        Assert.Throws<CryptographicException>(() => FriendCodeBundleSigner.VerifyOrThrow(bundle with { SelfSignature = badSig }, now));
    }

    private static void AssertNonP256CurvesRejected(string codeHash, DateTimeOffset expiresAt, DateTimeOffset now)
    {
        using var p384Signing = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var p384Exchange = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP384);
        var p384Public = new BrainPublicKeys(p384Signing.ExportSubjectPublicKeyInfo(), p384Exchange.ExportSubjectPublicKeyInfo());
        var p384Canonical = FriendCodeBundleSigner.BuildCanonicalBytes(codeHash, new BrainId("alice"), p384Public.SigningKey, p384Public.ExchangeKey, expiresAt, "https://cloud.example");
        var p384Bundle = new FriendCodeBundle(codeHash, new BrainId("alice"), p384Public.SigningKey, p384Public.ExchangeKey, p384Signing.SignData(p384Canonical, HashAlgorithmName.SHA256), "https://cloud.example", expiresAt);
        Assert.False(FriendCodeBundleSigner.Verify(p384Bundle, now));

        var pinDir = new InMemoryPinnedBrainKeyDirectory();
        Assert.Throws<CryptographicException>(() => pinDir.PinAsync(new BrainId("p384"), p384Public, TestContext.Current.CancellationToken).AsTask().GetAwaiter().GetResult());
    }

    [Fact]
    public async Task OneWayPostAndRequestResponseRoundTripAcrossTwoBrains()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero));
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var (aliceDir, bobDir) = await PinPairAsync(aliceBrain, aliceKeys, bobBrain, bobKeys, ct);

        await using var aliceOS = TestOS.Local();
        aliceOS.Register<RemoteSecretNoteNeuron>();
        var receiver = new BrainEnvelopeReceiver(b => b == aliceBrain, new BrainKeyPairSigner(aliceKeys), aliceDir.GetPinnedKeysAsync, aliceOS.Edge, (t, c, tok) => aliceOS.InvokeLocalAsync(t, c, tok), (t, c) => aliceOS.PostLocalAsync(t, c), timeProvider: clock);
        List<BrainEnvelope> oneWayPosted = [], rpcSent = [];
        TestOS? bobOSRef = null;
        var transport = new SealedRelayBrainTransport(
            new BrainKeyPairSigner(bobKeys), bobDir.GetPinnedKeysAsync, new DelegatingCallerAmbient(() => bobOSRef!.Callers),
            async (env, tok) => { rpcSent.Add(env); return await receiver.DeliverAsync(env, tok).ConfigureAwait(false); },
            async (env, tok) => { oneWayPosted.Add(env); _ = await receiver.DeliverAsync(env, tok).ConfigureAwait(false); },
            b => !b.IsSystem && b != bobBrain, bobBrain, timeProvider: clock);
        await using var bobOS = TestOS.Local(o => o.Services = new SingleServiceProvider(typeof(IBrainTransport), transport));
        bobOSRef = bobOS;

        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "shared-note");
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain))) { await aliceOS.Get<IOffers>(new NeuronId(aliceBrain, "component.offers", IOffers.DefaultKey)).Offer(noteId, "bob", Role.Editor, ct); }
        await AssertOneWayAndRpcAsync(bobOS, aliceOS, bobTransport: transport, bobBrain, noteId, clock, oneWayPosted, rpcSent, ct);
    }

    private static async Task<(InMemoryPinnedBrainKeyDirectory Alice, InMemoryPinnedBrainKeyDirectory Bob)> PinPairAsync(
        BrainId aliceBrain,
        BrainKeyPair aliceKeys,
        BrainId bobBrain,
        BrainKeyPair bobKeys,
        CancellationToken ct)
    {
        var aliceDir = new InMemoryPinnedBrainKeyDirectory();
        var bobDir = new InMemoryPinnedBrainKeyDirectory();
        await aliceDir.PinAsync(bobBrain, bobKeys.ExportPublicKeys(), ct);
        await bobDir.PinAsync(aliceBrain, aliceKeys.ExportPublicKeys(), ct);
        return (aliceDir, bobDir);
    }

    private static async Task AssertOneWayAndRpcAsync(
        TestOS bobOS,
        TestOS aliceOS,
        SealedRelayBrainTransport bobTransport,
        BrainId bobBrain,
        NeuronId noteId,
        TimeProvider clock,
        List<BrainEnvelope> oneWayPosted,
        List<BrainEnvelope> rpcSent,
        CancellationToken ct)
    {
        using (bobOS.Edge.Enter(bobOS.Edge.Person("bob", "bob", bobBrain)))
        {
            var writeCall = new RuntimeInvocation(string.Empty, "facts.transport.note", noteId.ToString(), nameof(IRemoteSecretNote.Write), [JsonSerializer.SerializeToElement("one-way-hello", RuntimeProtocol.Json)]);
            await bobTransport.PostRemoteAsync(noteId, writeCall, ct);

            var posted = Assert.Single(oneWayPosted);
            Assert.True(posted.OneWay);
            Assert.Equal(clock.GetUtcNow(), posted.SentAtUtc);
            Assert.Empty(rpcSent);
            await aliceOS.Idle();

            Assert.Equal("one-way-hello", await bobOS.Get<IRemoteSecretNote>(noteId).Read());
            var rpcEnvelope = Assert.Single(rpcSent);
            Assert.False(rpcEnvelope.OneWay);
            Assert.Equal(clock.GetUtcNow(), rpcEnvelope.SentAtUtc);
        }
    }

    [Fact]
    public async Task ReceiverRejectsReplayedMessageIdAndOutOfWindowSentAtUtc()
    {
        var ct = TestContext.Current.CancellationToken;
        var baseTime = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();

        await using var aliceOS = TestOS.Local();
        aliceOS.Register<RemoteSecretNoteNeuron>();
        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "replay-note");
        using (aliceOS.Edge.Enter(aliceOS.Edge.Person("alice", "alice", aliceBrain)))
        {
            await aliceOS.Get<IRemoteSecretNote>(noteId).Write("secret");
            await aliceOS.Get<IOffers>(new NeuronId(aliceBrain, "component.offers", IOffers.DefaultKey)).Offer(noteId, "bob", Role.Viewer, ct);
        }

        var receiver = new BrainEnvelopeReceiver(aliceBrain, aliceKeys, b => b == bobBrain ? bobKeys.ExportPublicKeys() : null, aliceOS.Edge, (t, c, tok) => aliceOS.InvokeLocalAsync(t, c, tok), clock: new FixedTimeProvider(baseTime));
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(new RemoteInvocationRequest(noteId, new RuntimeInvocation(string.Empty, "facts.transport.note", noteId.ToString(), nameof(IRemoteSecretNote.Read), []), "bob", "bob", bobBrain), RuntimeProtocol.Json);
        await AssertTimestampsAndReplayRejectedAsync(receiver, bobBrain, aliceBrain, bobKeys, aliceKeys, baseTime, plaintext, ct);
    }

    private static async Task AssertTimestampsAndReplayRejectedAsync(
        BrainEnvelopeReceiver receiver, BrainId bobBrain, BrainId aliceBrain, BrainKeyPair bobKeys, BrainKeyPair aliceKeys,
        DateTimeOffset baseTime, byte[] plaintext, CancellationToken ct)
    {
        var stale = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-stale", plaintext, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: baseTime.AddMinutes(-6));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(stale, ct));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-future", plaintext, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: baseTime.AddMinutes(6)), ct));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(stale with { SentAtUtc = null }, ct));

        var valid = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-valid-1", plaintext, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: baseTime.AddMinutes(-4));
        var reply = await receiver.DeliverAsync(valid, ct);
        Assert.Equal("msg-valid-1", reply.ReplyToMessageId);
        var replayError = await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(valid, ct));
        Assert.Contains("replay", replayError.Message, StringComparison.OrdinalIgnoreCase);
    }
}
