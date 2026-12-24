using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;

namespace IntoChat.Invocation;

public sealed class BrainEnvelopeReceiver : IBrainEnvelopeReceiver
{
    private static readonly BrainRelayJsonContext RequestJsonContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128,
        Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance },
    });

    private readonly Func<BrainId, bool> _isLocalBrain;
    private readonly IBrainKeySigner _signer;
    private readonly Func<BrainId, BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> _keyLookup;
    private readonly CallerAuthority _edge;
    private readonly Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> _invoke;
    private readonly Func<NeuronId, RuntimeInvocation, Task>? _post;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxClockSkew;
    private readonly BrainEnvelopeReplayCache _replayCache;
    private readonly Func<BrainId, BrainId, string, CancellationToken, ValueTask<bool>>? _verifyCallerAccount;
    private readonly Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? _verifyViaOffer;
    private readonly Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? _allowUnpinnedHandshake;

    public BrainEnvelopeReceiver(
        BrainId localBrain, BrainKeyPair localKeys, Func<BrainId, BrainPublicKeys?> keyLookup, CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null, TimeProvider? clock = null, TimeSpan? maxClockSkew = null,
        Func<BrainId, string, CancellationToken, ValueTask<bool>>? verifyCallerAccount = null, BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
        : this(brain => brain == localBrain, new BrainKeyPairSigner(localKeys), (_, sender, _) => ValueTask.FromResult(keyLookup(sender)),
            edge, invoke, post, clock, maxClockSkew,
            verifyCallerAccount is not null ? (_, sender, account, ct) => verifyCallerAccount(sender, account, ct) : null,
            replayCache, verifyViaOffer, allowUnpinnedHandshake)
    {
        ArgumentNullException.ThrowIfNull(keyLookup);
    }

    public BrainEnvelopeReceiver(
        Func<BrainId, bool> isLocalBrain, IBrainKeySigner signer, Func<BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> keyLookup, CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null, TimeProvider? timeProvider = null, TimeSpan? maxClockSkew = null,
        Func<BrainId, string, CancellationToken, ValueTask<bool>>? verifyCallerAccount = null, BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
        : this(isLocalBrain, signer, (_, sender, ct) => keyLookup(sender, ct), edge, invoke, post, timeProvider, maxClockSkew,
            verifyCallerAccount is not null ? (_, sender, account, ct) => verifyCallerAccount(sender, account, ct) : null,
            replayCache, verifyViaOffer, allowUnpinnedHandshake)
    {
        ArgumentNullException.ThrowIfNull(keyLookup);
    }

    public BrainEnvelopeReceiver(
        Func<BrainId, bool> isLocalBrain, IBrainKeySigner signer, Func<BrainId, BrainId, CancellationToken, ValueTask<BrainPublicKeys?>> scopedKeyLookup, CallerAuthority edge,
        Func<NeuronId, RuntimeInvocation, CancellationToken, Task<JsonElement?>> invoke,
        Func<NeuronId, RuntimeInvocation, Task>? post = null, TimeProvider? timeProvider = null, TimeSpan? maxClockSkew = null,
        Func<BrainId, BrainId, string, CancellationToken, ValueTask<bool>>? scopedVerifyCallerAccount = null, BrainEnvelopeReplayCache? replayCache = null,
        Func<BrainId, BrainId, RemoteViaProvenance, RuntimeInvocation, CancellationToken, ValueTask<bool>>? verifyViaOffer = null,
        Func<BrainEnvelope, RemoteInvocationRequest, BrainPublicKeys, bool>? allowUnpinnedHandshake = null)
    {
        ArgumentNullException.ThrowIfNull(isLocalBrain);
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(scopedKeyLookup);
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(invoke);
        var skew = maxClockSkew ?? SealedRelayBrainTransport.DefaultMaxClockSkew;
        if (skew < TimeSpan.Zero) { throw new ArgumentOutOfRangeException(nameof(maxClockSkew), skew, "Maximum clock skew cannot be negative."); }
        _isLocalBrain = isLocalBrain;
        _signer = signer;
        _keyLookup = scopedKeyLookup;
        _edge = edge;
        _invoke = invoke;
        _post = post;
        _clock = timeProvider ?? TimeProvider.System;
        _maxClockSkew = skew;
        _verifyCallerAccount = scopedVerifyCallerAccount;
        _verifyViaOffer = verifyViaOffer;
        _allowUnpinnedHandshake = allowUnpinnedHandshake;
        _replayCache = replayCache ?? new BrainEnvelopeReplayCache(retentionWindow: skew > TimeSpan.Zero ? skew + skew : TimeSpan.FromMinutes(1));
    }

    internal static bool IsWithinClockSkew(DateTimeOffset sentAtUtc, DateTimeOffset nowUtc, TimeSpan maxClockSkew)
    {
        var delta = nowUtc - sentAtUtc;
        return delta <= maxClockSkew && delta >= -maxClockSkew;
    }

    public async Task<BrainEnvelope> DeliverAsync(BrainEnvelope envelope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!_isLocalBrain(envelope.To)) { throw new CryptographicException($"Envelope target '{envelope.To.Value}' is not hosted by this receiver."); }
        var now = _clock.GetUtcNow();
        SealedRelayBrainTransport.ValidateFreshnessAndReplayPrecheck(envelope, now, _maxClockSkew, _replayCache);
        var (senderKeys, isUnpinnedHandshake) = await ResolveSenderKeysAsync(envelope, cancellationToken).ConfigureAwait(false);
        var plaintext = await BrainEnvelopeSealer.OpenAsync(envelope, _signer, senderKeys, cancellationToken).ConfigureAwait(false);
        var request = JsonSerializer.Deserialize(plaintext, RequestJsonContext.RemoteInvocationRequest)
            ?? throw new InvalidDataException("Remote invocation payload was null.");
        if (isUnpinnedHandshake && !_allowUnpinnedHandshake!(envelope, request, senderKeys))
        {
            throw new CryptographicException($"Unpinned sender brain '{envelope.From.Value}' is not permitted to invoke '{request.Target}.{request.Call.Method}'.");
        }
        if (!_replayCache.TryAccept(envelope.From, envelope.MessageId, now))
        {
            throw new CryptographicException($"Duplicate BrainEnvelope message '{envelope.MessageId}' from '{envelope.From.Value}' rejected as replay.");
        }
        var response = await AuthorizeAndExecuteAsync(envelope, request, senderKeys, isUnpinnedHandshake, now, cancellationToken).ConfigureAwait(false);
        var replyPlaintext = JsonSerializer.SerializeToUtf8Bytes(response, BrainRelayJsonContext.Default.RemoteInvocationResponse);
        return await BrainEnvelopeSealer.SealAsync(
            envelope.To, envelope.From, Guid.NewGuid().ToString("N"), replyPlaintext, _signer, senderKeys,
            replyToMessageId: envelope.MessageId, sentAtUtc: _clock.GetUtcNow(), oneWay: false, ct: cancellationToken).ConfigureAwait(false);
    }

    private async Task<(BrainPublicKeys Keys, bool IsUnpinned)> ResolveSenderKeysAsync(BrainEnvelope envelope, CancellationToken ct)
    {
        var pinned = await _keyLookup(envelope.To, envelope.From, ct).ConfigureAwait(false);
        if (pinned is not null) { return (pinned, false); }
        if (_allowUnpinnedHandshake is not null && envelope.SenderPublicKeys is { } candidateKeys)
        {
            BrainPublicKeyValidation.ValidateNistP256(candidateKeys);
            return (candidateKeys, true);
        }
        throw new CryptographicException($"No public keys are known for sender brain '{envelope.From.Value}'.");
    }

    private async Task<RemoteInvocationResponse> AuthorizeAndExecuteAsync(
        BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderKeys, bool isUnpinnedHandshake, DateTimeOffset now, CancellationToken ct)
    {
        if (await ValidateRoutingAndProvenanceAsync(envelope, request, senderKeys, isUnpinnedHandshake, now, ct).ConfigureAwait(false) is { } denied)
        {
            return denied;
        }
        var verifiedCaller = _edge.VerifiedRemotePerson(request.CallerPrincipal, request.CallerAccount, envelope.From, via: request.ViaProvenance?.Via);
        using var _ = _edge.Enter(verifiedCaller);
        try
        {
            if ((request.OneWay || envelope.OneWay) && _post is not null)
            {
                await _post(request.Target, request.Call).ConfigureAwait(false);
                return new RemoteInvocationResponse();
            }
            return new RemoteInvocationResponse(Result: await _invoke(request.Target, request.Call, ct).ConfigureAwait(false));
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            return new RemoteInvocationResponse(ErrorType: error.GetType().Name, ErrorMessage: error.Message);
        }
    }

    private async Task<RemoteInvocationResponse?> ValidateRoutingAndProvenanceAsync(
        BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderKeys, bool isUnpinnedHandshake, DateTimeOffset now, CancellationToken ct)
    {
        if (request.CallerBrain != envelope.From || request.Target.Brain != envelope.To)
        {
            return Unauthorized($"Remote invocation routing mismatch: envelope from '{envelope.From.Value}' to '{envelope.To.Value}' carried caller brain '{request.CallerBrain.Value}' for target '{request.Target}'.");
        }
        if (string.IsNullOrWhiteSpace(request.CallerAccount) || string.IsNullOrWhiteSpace(request.CallerPrincipal))
        {
            return Unauthorized("Remote invocation caller account and principal must be non-empty.");
        }
        if (!isUnpinnedHandshake && _verifyCallerAccount is not null && !await _verifyCallerAccount(envelope.To, envelope.From, request.CallerAccount, ct).ConfigureAwait(false))
        {
            return Unauthorized($"Caller account '{request.CallerAccount}' is not authorized for sender brain '{envelope.From.Value}'.");
        }
        if (request.ViaProvenance is { } viaProof && !RemoteViaProvenanceSigner.Verify(viaProof, envelope.From, request.Target, request.CallerAccount, senderKeys, now, _maxClockSkew))
        {
            return Unauthorized("Remote invocation Via provenance failed cryptographic verification, binding, or freshness checks.");
        }
        if (request.ViaProvenance is { } verifiedVia && _verifyViaOffer is not null && !await _verifyViaOffer(envelope.To, envelope.From, verifiedVia, request.Call, ct).ConfigureAwait(false))
        {
            return Unauthorized("Remote invocation Via provenance was refused by offer policy.");
        }
        return null;
    }

    private static RemoteInvocationResponse Unauthorized(string message)
        => new(ErrorType: nameof(UnauthorizedAccessException), ErrorMessage: message);
}
