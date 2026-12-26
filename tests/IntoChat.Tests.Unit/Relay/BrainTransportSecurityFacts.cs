using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;

namespace IntoChat.Tests.Unit.Invocation;

public sealed class BrainTransportSecurityFacts
{
    internal static readonly DateTimeOffset FixedNow = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    internal sealed class ManualTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow += delta;
        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
    }

    internal static BrainEnvelope SealRequest(
        BrainId from,
        BrainId to,
        BrainKeyPair senderKeys,
        BrainPublicKeys recipientPublicKeys,
        RemoteInvocationRequest request,
        string messageId = "msg-1",
        DateTimeOffset? sentAtUtc = null)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(request, RuntimeProtocol.Json);
        return BrainEnvelopeSealer.Seal(from, to, messageId, plaintext, senderKeys, recipientPublicKeys, sentAtUtc: sentAtUtc ?? FixedNow);
    }

    internal static RemoteInvocationResponse OpenResponse(BrainEnvelope reply, BrainKeyPair senderKeys, BrainPublicKeys receiverPublicKeys)
    {
        var plaintext = BrainEnvelopeSealer.Open(reply, senderKeys, receiverPublicKeys);
        return JsonSerializer.Deserialize<RemoteInvocationResponse>(plaintext, RuntimeProtocol.Json)
            ?? throw new InvalidDataException("Reply payload was null.");
    }

    internal static RemoteInvocationRequest CreateRequest(
        BrainId targetBrain,
        BrainId callerBrain,
        string callerAccount = "bob",
        string callerPrincipal = "bob") =>
        new(
            Target: new NeuronId(targetBrain, "facts.transport.note", "note-1"),
            Call: new RuntimeInvocation("facts.transport.note", nameof(IRemoteSecretNote), "note-1", "Read", []),
            CallerAccount: callerAccount,
            CallerPrincipal: callerPrincipal,
            CallerBrain: callerBrain,
            OneWay: false);

    [Fact]
    public void TamperedEnvelopeFieldsThrowCryptographicException()
    {
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var plaintext = "sensitive-payload"u8.ToArray();
        var envelope = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-tamper-1", plaintext, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: FixedNow);

        Assert.Equal(FixedNow, envelope.SentAtUtc);
        Assert.Equal(plaintext, BrainEnvelopeSealer.Open(envelope, aliceKeys, bobKeys.ExportPublicKeys()));

        var badCiphertext = (byte[])envelope.Ciphertext.Clone();
        badCiphertext[0] ^= 0x01;
        var badSignature = (byte[])envelope.Signature.Clone();
        badSignature[0] ^= 0x01;

        AssertEnvelopeTamperRejected(envelope with { Ciphertext = badCiphertext }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { Signature = badSignature }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { From = new BrainId("mallory") }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { To = new BrainId("charlie") }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { MessageId = "msg-tamper-2" }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { SentAtUtc = FixedNow.AddSeconds(1) }, aliceKeys, bobKeys);
        AssertEnvelopeTamperRejected(envelope with { SentAtUtc = null }, aliceKeys, bobKeys);
    }

    private static void AssertEnvelopeTamperRejected(BrainEnvelope tampered, BrainKeyPair aliceKeys, BrainKeyPair bobKeys) =>
        Assert.Throws<CryptographicException>(() => BrainEnvelopeSealer.Open(tampered, aliceKeys, bobKeys.ExportPublicKeys()));

    [Fact]
    public void EnvelopeWithSentAtUtcRoundTripsThroughJsonAndOpensCleanly()
    {
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();

        var sentAt = new DateTimeOffset(2026, 11, 27, 12, 34, 56, 789, TimeSpan.Zero).AddTicks(1234);
        var plaintext = "roundtrip-payload"u8.ToArray();
        var envelope = BrainEnvelopeSealer.Seal(bobBrain, aliceBrain, "msg-json-1", plaintext, bobKeys, aliceKeys.ExportPublicKeys(), sentAtUtc: sentAt);

        var json = JsonSerializer.SerializeToUtf8Bytes(envelope, RuntimeProtocol.Json);
        var deserialized = JsonSerializer.Deserialize<BrainEnvelope>(json, RuntimeProtocol.Json);

        Assert.NotNull(deserialized);
        Assert.Equal(sentAt, deserialized.SentAtUtc);
        Assert.Equal(plaintext, BrainEnvelopeSealer.Open(deserialized, aliceKeys, bobKeys.ExportPublicKeys()));
    }

    [Fact]
    public async Task ReplayedMessageIdThrowsCryptographicExceptionAndDoesNotReinvokeTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var clock = new ManualTimeProvider(FixedNow);
        var invokeCount = 0;
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = CreateCountingReceiver(aliceBrain, aliceKeys, bobBrain, bobKeys, aliceOS, clock, () => invokeCount++);

        var request = CreateRequest(aliceBrain, bobBrain);
        var envelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: "msg-replay-1", sentAtUtc: FixedNow);

        var reply = await receiver.DeliverAsync(envelope, ct);
        Assert.Null(OpenResponse(reply, bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(1, invokeCount);

        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(envelope, ct));
        Assert.Equal(1, invokeCount);
    }

    [Fact]
    public async Task InvalidSignatureDoesNotPoisonReplayCacheForSubsequentValidEnvelope()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        using var attackerKeys = BrainKeyPair.Generate();
        var clock = new ManualTimeProvider(FixedNow);
        var invokeCount = 0;
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = CreateCountingReceiver(aliceBrain, aliceKeys, bobBrain, bobKeys, aliceOS, clock, () => invokeCount++);

        const string sharedMessageId = "msg-poison-attempt";
        var request = CreateRequest(aliceBrain, bobBrain);
        var forgedEnvelope = SealRequest(bobBrain, aliceBrain, attackerKeys, aliceKeys.ExportPublicKeys(), request, messageId: sharedMessageId, sentAtUtc: FixedNow);
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(forgedEnvelope, ct));
        Assert.Equal(0, invokeCount);

        var validEnvelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: sharedMessageId, sentAtUtc: FixedNow);
        var reply = await receiver.DeliverAsync(validEnvelope, ct);
        Assert.Null(OpenResponse(reply, bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(1, invokeCount);
    }

    internal static BrainEnvelopeReceiver CreateCountingReceiver(
        BrainId aliceBrain,
        BrainKeyPair aliceKeys,
        BrainId bobBrain,
        BrainKeyPair bobKeys,
        RingZeroTestHarness aliceOS,
        TimeProvider clock,
        Action onInvoke) =>
        TestRelayFactory.CreateReceiver(
            aliceBrain,
            aliceKeys,
            brain => brain == bobBrain ? bobKeys.ExportPublicKeys() : null,
            aliceOS.Edge,
            (_, _, _) =>
            {
                onInvoke();
                return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement("ok", RuntimeProtocol.Json));
            },
            clock: clock);
}
