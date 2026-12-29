using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using IntoChat.Testing;
using static IntoChat.Tests.Unit.Invocation.BrainTransportSecurityFacts;

namespace IntoChat.Tests.Unit.Invocation;

public sealed class BrainTransportCallerFacts
{
    private sealed class DelegatingCallerAmbient(Func<ICallerAmbient> resolve) : ICallerAmbient
    {
        public Caller? Current => resolve().Current;
    }

    [Fact]
    public async Task ExpiredFutureSkewedAndMissingSentAtUtcThrowCryptographicException()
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

        var expiredEnvelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: "msg-expired", sentAtUtc: FixedNow.AddMinutes(-6));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(expiredEnvelope, ct));

        var futureEnvelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: "msg-future", sentAtUtc: FixedNow.AddMinutes(6));
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(futureEnvelope, ct));

        var missingTs = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: "msg-missing-ts", sentAtUtc: FixedNow) with { SentAtUtc = null };
        await Assert.ThrowsAsync<CryptographicException>(() => receiver.DeliverAsync(missingTs, ct));
        Assert.Equal(0, invokeCount);

        var freshEnvelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: "msg-fresh", sentAtUtc: FixedNow.AddMinutes(-4));
        var reply = await receiver.DeliverAsync(freshEnvelope, ct);
        Assert.Null(OpenResponse(reply, bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(1, invokeCount);
    }

    [Fact]
    public async Task StaleOrMissingReplyTimestampRejectedByTransport()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var clock = new ManualTimeProvider(FixedNow);
        var directory = new Dictionary<BrainId, BrainPublicKeys>
        {
            [aliceBrain] = aliceKeys.ExportPublicKeys(),
            [bobBrain] = bobKeys.ExportPublicKeys(),
        };
        await using var bobOS = RingZeroTestHarness.Create();
        var noteId = new NeuronId(aliceBrain, "facts.transport.note", "note-1");
        var call = new RuntimeInvocation("facts.transport.note", nameof(IRemoteSecretNote), "note-1", "Read", []);

        using (bobOS.Edge.Enter(bobOS.Edge.Person("bob", "bob", bobBrain)))
        {
            await AssertThrowsCryptoForReplyAsync(bobOS, bobBrain, aliceBrain, bobKeys, aliceKeys, directory, clock, noteId, call, FixedNow.AddMinutes(-6), false, ct);
            await AssertThrowsCryptoForReplyAsync(bobOS, bobBrain, aliceBrain, bobKeys, aliceKeys, directory, clock, noteId, call, FixedNow.AddMinutes(6), false, ct);
            await AssertThrowsCryptoForReplyAsync(bobOS, bobBrain, aliceBrain, bobKeys, aliceKeys, directory, clock, noteId, call, FixedNow, true, ct);
        }
    }

    private static async Task AssertThrowsCryptoForReplyAsync(
        RingZeroTestHarness bobOS,
        BrainId bobBrain,
        BrainId aliceBrain,
        BrainKeyPair bobKeys,
        BrainKeyPair aliceKeys,
        Dictionary<BrainId, BrainPublicKeys> directory,
        TimeProvider clock,
        NeuronId noteId,
        RuntimeInvocation call,
        DateTimeOffset replyTimestamp,
        bool stripTimestamp,
        CancellationToken ct)
    {
        var transport = TestRelayFactory.CreateTransport(
            bobBrain,
            bobKeys,
            brain => directory.TryGetValue(brain, out var k) ? k : null,
            new DelegatingCallerAmbient(() => bobOS.Callers),
            (req, _) => Task.FromResult(BuildReply(req, aliceBrain, bobBrain, aliceKeys, bobKeys, replyTimestamp, stripTimestamp)),
            clock: clock);
        await Assert.ThrowsAsync<CryptographicException>(() => transport.InvokeRemoteAsync(noteId, call, ct));
    }

    private static BrainEnvelope BuildReply(
        BrainEnvelope req,
        BrainId aliceBrain,
        BrainId bobBrain,
        BrainKeyPair aliceKeys,
        BrainKeyPair bobKeys,
        DateTimeOffset replyTimestamp,
        bool stripTimestamp)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(
            new RemoteInvocationResponse(Result: JsonSerializer.SerializeToElement("ok", RuntimeProtocol.Json)),
            RuntimeProtocol.Json);
        var sealedReply = BrainEnvelopeSealer.Seal(aliceBrain, bobBrain, Guid.NewGuid().ToString("N"), payload, aliceKeys, bobKeys.ExportPublicKeys(), replyToMessageId: req.MessageId, sentAtUtc: replyTimestamp);
        return stripTimestamp ? sealedReply with { SentAtUtc = null } : sealedReply;
    }

    [Fact]
    public async Task CallerBrainOrTargetBrainMismatchReturnsUnauthorizedAccessException()
    {
        var ct = TestContext.Current.CancellationToken;
        var aliceBrain = new BrainId("alice");
        var bobBrain = new BrainId("bob");
        var charlieBrain = new BrainId("charlie");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var clock = new ManualTimeProvider(FixedNow);
        var invokeCount = 0;
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = CreateCountingReceiver(aliceBrain, aliceKeys, bobBrain, bobKeys, aliceOS, clock, () => invokeCount++);

        var spoofedCallerEnv = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), CreateRequest(aliceBrain, charlieBrain), messageId: "msg-mismatch-caller", sentAtUtc: FixedNow);
        Assert.Equal(nameof(UnauthorizedAccessException), OpenResponse(await receiver.DeliverAsync(spoofedCallerEnv, ct), bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);

        var wrongTargetEnv = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), CreateRequest(charlieBrain, bobBrain), messageId: "msg-mismatch-target", sentAtUtc: FixedNow);
        Assert.Equal(nameof(UnauthorizedAccessException), OpenResponse(await receiver.DeliverAsync(wrongTargetEnv, ct), bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(0, invokeCount);
    }

    [Fact]
    public async Task SpoofedCallerAccountRejectedByVerifyCallerAccountHookNeverInvokesTarget()
    {
        var ct = TestContext.Current.CancellationToken;
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        var invokeCount = 0;
        var verifiedPairs = new List<(BrainId Brain, string Account)>();
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = CreateAccountVerifyingReceiver(aliceBrain, bobBrain, aliceKeys, bobKeys, aliceOS, () => invokeCount++, verifiedPairs);

        var spoofedEnv = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), CreateRequest(aliceBrain, bobBrain, "alice-admin", "alice-admin"), messageId: "msg-spoof-acct", sentAtUtc: FixedNow);
        Assert.Equal(nameof(UnauthorizedAccessException), OpenResponse(await receiver.DeliverAsync(spoofedEnv, ct), bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(0, invokeCount);
        Assert.Equal((bobBrain, "alice-admin"), Assert.Single(verifiedPairs));

        var validEnv = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), CreateRequest(aliceBrain, bobBrain, "bob-owner", "bob-owner"), messageId: "msg-valid-acct", sentAtUtc: FixedNow);
        Assert.Null(OpenResponse(await receiver.DeliverAsync(validEnv, ct), bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal((1, 2, (bobBrain, "bob-owner")), (invokeCount, verifiedPairs.Count, verifiedPairs[1]));
    }

    private static BrainEnvelopeReceiver CreateAccountVerifyingReceiver(
        BrainId aliceBrain, BrainId bobBrain, BrainKeyPair aliceKeys, BrainKeyPair bobKeys,
        RingZeroTestHarness aliceOS, Action onInvoke, List<(BrainId, string)> verifiedPairs)
        => TestRelayFactory.CreateReceiver(
            aliceBrain, aliceKeys, brain => brain == bobBrain ? bobKeys.ExportPublicKeys() : null, aliceOS.Edge,
            (_, _, _) => { onInvoke(); return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement("ok", RuntimeProtocol.Json)); },
            clock: new ManualTimeProvider(FixedNow),
            verifyCallerAccount: (fromBrain, account, _) => { verifiedPairs.Add((fromBrain, account)); return ValueTask.FromResult(fromBrain == bobBrain && string.Equals(account, "bob-owner", StringComparison.Ordinal)); });

    [Theory]
    [InlineData("", "bob")]
    [InlineData("   ", "bob")]
    [InlineData("bob", "")]
    [InlineData("bob", "   ")]
    public async Task EmptyOrWhitespaceCallerAccountOrPrincipalReturnsUnauthorizedAccessException(string callerAccount, string callerPrincipal)
    {
        var ct = TestContext.Current.CancellationToken;
        BrainId aliceBrain = new("alice"), bobBrain = new("bob");
        using var aliceKeys = BrainKeyPair.Generate();
        using var bobKeys = BrainKeyPair.Generate();
        int invokeCount = 0;
        var hookCalled = false;
        await using var aliceOS = RingZeroTestHarness.Create();
        var receiver = TestRelayFactory.CreateReceiver(
            aliceBrain, aliceKeys, brain => brain == bobBrain ? bobKeys.ExportPublicKeys() : null, aliceOS.Edge,
            (_, _, _) => { invokeCount++; return Task.FromResult<JsonElement?>(null); },
            clock: new ManualTimeProvider(FixedNow),
            verifyCallerAccount: (_, _, _) => { hookCalled = true; return ValueTask.FromResult(true); });

        var request = CreateRequest(aliceBrain, bobBrain, callerAccount: callerAccount, callerPrincipal: callerPrincipal);
        var envelope = SealRequest(bobBrain, aliceBrain, bobKeys, aliceKeys.ExportPublicKeys(), request, messageId: $"msg-empty-{Guid.NewGuid():N}", sentAtUtc: FixedNow);
        Assert.Equal(nameof(UnauthorizedAccessException), OpenResponse(await receiver.DeliverAsync(envelope, ct), bobKeys, aliceKeys.ExportPublicKeys()).ErrorType);
        Assert.Equal(0, invokeCount);
        Assert.False(hookCalled);
    }
}
