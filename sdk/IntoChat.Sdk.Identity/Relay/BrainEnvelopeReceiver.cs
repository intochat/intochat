using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Sdk.Identity.Relay;

public interface IBrainEnvelopeDispatcher
{
    Task<JsonElement?> InvokeAsync(NeuronId target, RuntimeInvocation call, CancellationToken ct);
    Task PostAsync(NeuronId target, RuntimeInvocation call) => InvokeAsync(target, call, CancellationToken.None);
    bool SupportsPost => true;
}

public interface IBrainEnvelopeTrustVerifier
{
    bool IsLocalBrain(BrainId brain);
    ValueTask<BrainPublicKeys?> GetSenderKeysAsync(BrainId recipient, BrainId sender, CancellationToken ct);
    ValueTask<bool> VerifyCallerAccountAsync(BrainId recipient, BrainId sender, string accountId, CancellationToken ct) => ValueTask.FromResult(true);
    ValueTask<bool> VerifyViaOfferAsync(BrainId recipient, BrainId sender, RemoteViaProvenance via, RuntimeInvocation call, CancellationToken ct) => ValueTask.FromResult(true);
    bool SupportsUnpinnedHandshake => false;
    bool AllowUnpinnedHandshake(BrainEnvelope envelope, RemoteInvocationRequest request, BrainPublicKeys senderKeys) => false;
}

public sealed class BrainEnvelopeReceiver : IBrainEnvelopeReceiver
{
    private static readonly BrainRelayJsonContext RequestJsonContext = new(new JsonSerializerOptions(JsonSerializerDefaults.Web)
    {
        MaxDepth = 128,
        Converters = { BrainIdJsonConverter.Instance, NeuronIdJsonConverter.Instance },
    });

    private readonly IBrainKeySigner _signer;
    private readonly IBrainEnvelopeTrustVerifier _trust;
    private readonly CallerAuthority _edge;
    private readonly IBrainEnvelopeDispatcher _dispatcher;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxClockSkew;
    private readonly BrainEnvelopeReplayCache _replayCache;

    public BrainEnvelopeReceiver(
        IBrainKeySigner signer,
        IBrainEnvelopeTrustVerifier trust,
        CallerAuthority edge,
        IBrainEnvelopeDispatcher dispatcher,
        TimeProvider? timeProvider = null,
        TimeSpan? maxClockSkew = null,
        BrainEnvelopeReplayCache? replayCache = null)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(trust);
        ArgumentNullException.ThrowIfNull(edge);
        ArgumentNullException.ThrowIfNull(dispatcher);
        var skew = maxClockSkew ?? TimeSpan.FromMinutes(5);
        if (skew < TimeSpan.Zero) { throw new ArgumentOutOfRangeException(nameof(maxClockSkew), skew, "Maximum clock skew cannot be negative."); }
        _signer = signer;
        _trust = trust;
        _edge = edge;
        _dispatcher = dispatcher;
        _clock = timeProvider ?? TimeProvider.System;
        _maxClockSkew = skew;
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
        if (!_trust.IsLocalBrain(envelope.To)) { throw new CryptographicException($"Envelope target '{envelope.To.Value}' is not hosted by this receiver."); }
        var now = _clock.GetUtcNow();
        if (envelope.SentAtUtc is { } sentAt && !IsWithinClockSkew(sentAt, now, _maxClockSkew)) { throw new CryptographicException($"Envelope '{envelope.MessageId}' timestamp '{sentAt:O}' is outside the allowed clock skew."); }
        if (_replayCache.Contains(envelope.From, envelope.MessageId, now)) { throw new CryptographicException($"Envelope '{envelope.MessageId}' from '{envelope.From.Value}' is a replay."); }
        var (senderKeys, isUnpinnedHandshake) = await ResolveSenderKeysAsync(envelope, cancellationToken).ConfigureAwait(false);
        var plaintext = await BrainEnvelopeSealer.OpenAsync(envelope, _signer, senderKeys, cancellationToken).ConfigureAwait(false);
        var request = JsonSerializer.Deserialize(plaintext, RequestJsonContext.RemoteInvocationRequest)
            ?? throw new InvalidDataException("Remote invocation payload was null.");
        if (isUnpinnedHandshake && !_trust.AllowUnpinnedHandshake(envelope, request, senderKeys))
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
        var pinned = await _trust.GetSenderKeysAsync(envelope.To, envelope.From, ct).ConfigureAwait(false);
        if (pinned is not null) { return (pinned, false); }
        if (_trust.SupportsUnpinnedHandshake && envelope.SenderPublicKeys is { } candidateKeys)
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
            if ((request.OneWay || envelope.OneWay) && _dispatcher.SupportsPost)
            {
                await _dispatcher.PostAsync(request.Target, request.Call).ConfigureAwait(false);
                return new RemoteInvocationResponse();
            }
            return new RemoteInvocationResponse(Result: await _dispatcher.InvokeAsync(request.Target, request.Call, ct).ConfigureAwait(false));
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
        if (!isUnpinnedHandshake && !await _trust.VerifyCallerAccountAsync(envelope.To, envelope.From, request.CallerAccount, ct).ConfigureAwait(false))
        {
            return Unauthorized($"Caller account '{request.CallerAccount}' is not authorized for sender brain '{envelope.From.Value}'.");
        }
        if (request.ViaProvenance is { } viaProof && !RemoteViaProvenanceSigner.Verify(viaProof, envelope.From, request.Target, request.CallerAccount, senderKeys, now, _maxClockSkew))
        {
            return Unauthorized("Remote invocation Via provenance failed cryptographic verification, binding, or freshness checks.");
        }
        if (request.ViaProvenance is { } verifiedVia && !await _trust.VerifyViaOfferAsync(envelope.To, envelope.From, verifiedVia, request.Call, ct).ConfigureAwait(false))
        {
            return Unauthorized("Remote invocation Via provenance was refused by offer policy.");
        }
        return null;
    }

    private static RemoteInvocationResponse Unauthorized(string message)
        => new(ErrorType: nameof(UnauthorizedAccessException), ErrorMessage: message);
}
