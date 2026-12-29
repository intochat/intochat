using System.Text.Json;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Tests.Unit.Invocation;

internal static class TestRelayFactory
{
    public static BrainEnvelopeReceiver CreateReceiver(
        BrainId localBrain,
        BrainKeyPair localKeys,
        Func<BrainId, BrainPublicKeys?> keyLookup,
        CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null,
        TimeProvider? clock = null,
        TimeSpan? maxClockSkew = null,
        Func<BrainId, string, CancellationToken, ValueTask<bool>>? verifyCallerAccount = null,
        BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
        => new(
            new BrainKeyPairSigner(localKeys),
            new TestTrustVerifier(
                b => b == localBrain,
                (_, sender, _) => ValueTask.FromResult(keyLookup(sender)),
                verifyCallerAccount is not null ? (_, sender, account, ct) => verifyCallerAccount(sender, account, ct) : null,
                verifyViaOffer,
                allowUnpinnedHandshake),
            edge,
            new TestDispatcher(invoke, post),
            clock,
            maxClockSkew,
            replayCache);

    public static BrainEnvelopeReceiver CreateReceiver(
        Func<BrainId, bool> isLocalBrain,
        IBrainKeySigner signer,
        Func<BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup,
        CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null,
        TimeProvider? timeProvider = null,
        TimeSpan? maxClockSkew = null,
        Func<BrainId, string, CancellationToken, ValueTask<bool>>? verifyCallerAccount = null,
        BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
        => new(
            signer,
            new TestTrustVerifier(
                isLocalBrain,
                (_, sender, ct) => keyLookup(sender, ct),
                verifyCallerAccount is not null ? (_, sender, account, ct) => verifyCallerAccount(sender, account, ct) : null,
                verifyViaOffer,
                allowUnpinnedHandshake),
            edge,
            new TestDispatcher(invoke, post),
            timeProvider,
            maxClockSkew,
            replayCache);

    public static BrainEnvelopeReceiver CreateReceiver(
        Func<BrainId, bool> isLocalBrain,
        IBrainKeySigner signer,
        Func<BrainId, BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> scopedKeyLookup,
        CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null,
        TimeProvider? timeProvider = null,
        TimeSpan? maxClockSkew = null,
        Func<BrainId, BrainId, string, CancellationToken, ValueTask<bool>>? scopedVerifyCallerAccount = null,
        BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
        => new(
            signer,
            new TestTrustVerifier(isLocalBrain, scopedKeyLookup, scopedVerifyCallerAccount, verifyViaOffer, allowUnpinnedHandshake),
            edge,
            new TestDispatcher(invoke, post),
            timeProvider,
            maxClockSkew,
            replayCache);

    public static SealedRelayBrainTransport CreateTransport(
        BrainId localBrain,
        BrainKeyPair localKeys,
        Func<BrainId, BrainPublicKeys?> keyLookup,
        ICallerAmbient callers,
        Func<BrainEnvelope, CancellationToken, Task<BrainEnvelope>> relay,
        Func<BrainId, bool>? isRemote = null,
        TimeProvider? clock = null,
        TimeSpan? maxClockSkew = null,
        Func<BrainEnvelope, CancellationToken, Task>? postRelay = null,
        BrainEnvelopeReplayCache? replayCache = null,
        Func<NeuronId, RuntimeInvocation, Caller, bool>? includeSenderPublicKeys = null)
        => new(
            new BrainKeyPairSigner(localKeys),
            callers,
            new TestRelayEndpoint((b, _) => ValueTask.FromResult(keyLookup(b)), relay, postRelay, isRemote, includeSenderPublicKeys),
            localBrain,
            clock,
            maxClockSkew,
            replayCache);

    public static SealedRelayBrainTransport CreateTransport(
        IBrainKeySigner signer,
        Func<BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup,
        ICallerAmbient callers,
        Func<BrainEnvelope, CancellationToken, Task<BrainEnvelope>> relay,
        Func<BrainEnvelope, CancellationToken, Task>? postRelay = null,
        Func<BrainId, bool>? isRemote = null,
        BrainId? localBrain = null,
        TimeProvider? timeProvider = null,
        TimeSpan? maxClockSkew = null,
        BrainEnvelopeReplayCache? replayCache = null,
        Func<NeuronId, RuntimeInvocation, Caller, bool>? includeSenderPublicKeys = null)
        => new(
            signer,
            callers,
            new TestRelayEndpoint(keyLookup, relay, postRelay, isRemote, includeSenderPublicKeys),
            localBrain,
            timeProvider,
            maxClockSkew,
            replayCache);

    private sealed class TestTrustVerifier(
        Func<BrainId, bool> isLocalBrain,
        Func<BrainId, BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup,
        Func<BrainId, BrainId, string, CancellationToken, ValueTask<bool>>? verifyCallerAccount,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake) : IBrainEnvelopeTrustVerifier
    {
        public bool SupportsUnpinnedHandshake => allowUnpinnedHandshake is not null;
        public bool IsLocalBrain(BrainId brain) => isLocalBrain(brain);
        public ValueTask<BrainPublicKeys?> GetSenderKeysAsync(BrainId recipient, BrainId sender, CancellationToken ct) => keyLookup(recipient, sender, ct);
        public ValueTask<bool> VerifyCallerAccountAsync(BrainId recipient, BrainId sender, string accountId, CancellationToken ct)
            => verifyCallerAccount is not null ? verifyCallerAccount(recipient, sender, accountId, ct) : ValueTask.FromResult(true);
        public ValueTask<bool> VerifyViaOfferAsync(BrainId recipient, BrainId sender, RemoteViaProvenance via, RuntimeInvocation call, CancellationToken ct)
            => verifyViaOffer is not null ? verifyViaOffer(recipient, sender, via, call, ct) : ValueTask.FromResult(true);
        public bool AllowUnpinnedHandshake(BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderKeys)
            => allowUnpinnedHandshake?.Invoke(envelope, request, senderKeys) ?? false;
    }

    private sealed class TestDispatcher(
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post) : IBrainEnvelopeDispatcher
    {
        public bool SupportsPost => post is not null;
        public Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken ct) => invoke(target, call, ct);
        public Task PostAsync(NeuronId target, RuntimeInvocation call) => post!(target, call);
    }

    private sealed class TestRelayEndpoint(
        Func<BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup,
        Func<BrainEnvelope, CancellationToken, Task<BrainEnvelope>> relay,
        Func<BrainEnvelope, CancellationToken, Task>? postRelay,
        Func<BrainId, bool>? isRemote,
        Func<NeuronId, RuntimeInvocation, Caller, bool>? includeSenderPublicKeys) : IBrainRelayEndpoint
    {
        public bool SupportsOneWay => postRelay is not null;
        public ValueTask<BrainPublicKeys?> GetRecipientKeysAsync(BrainId targetBrain, CancellationToken ct) => keyLookup(targetBrain, ct);
        public Task<BrainEnvelope> SendAndWaitReplyAsync(BrainEnvelope envelope, CancellationToken ct) => relay(envelope, ct);
        public Task SendOneWayAsync(BrainEnvelope envelope, CancellationToken ct) => postRelay!(envelope, ct);
        public bool? IsRemote(BrainId brain) => isRemote is not null ? isRemote(brain) : null;
        public bool IncludeSenderPublicKeys(NeuronId target, RuntimeInvocation call, Caller caller)
            => includeSenderPublicKeys?.Invoke(target, call, caller) ?? false;
    }
}
