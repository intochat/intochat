using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;

namespace IntoChat.Invocation;

public interface IBrainRelayEndpoint
{
    ValueTask<BrainPublicKeys?> GetRecipientKeysAsync(BrainId targetBrain, CancellationToken ct);
    Task<BrainEnvelope> SendAndWaitReplyAsync(BrainEnvelope envelope, CancellationToken ct);
    Task SendOneWayAsync(BrainEnvelope envelope, CancellationToken ct) => SendAndWaitReplyAsync(envelope, ct);
    bool SupportsOneWay => false;
    bool? IsRemote(BrainId brain) => null;
    bool IncludeSenderPublicKeys(NeuronId target, RuntimeInvocation call, Caller caller) => false;
}

public sealed class SealedRelayBrainTransport : IBrainTransport
{
    internal static readonly TimeSpan DefaultMaxClockSkew = BrainEnvelopeSealer.DefaultMaxClockSkew;

    private readonly BrainId? _localBrain;
    private readonly IBrainKeySigner _signer;
    private readonly ICallerAmbient _callers;
    private readonly IBrainRelayEndpoint _endpoint;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _maxClockSkew;
    private readonly BrainEnvelopeReplayCache _replayCache;

    public SealedRelayBrainTransport(
        IBrainKeySigner signer,
        ICallerAmbient callers,
        IBrainRelayEndpoint endpoint,
        BrainId? localBrain = null,
        TimeProvider? timeProvider = null,
        TimeSpan? maxClockSkew = null,
        BrainEnvelopeReplayCache? replayCache = null)
    {
        ArgumentNullException.ThrowIfNull(signer);
        ArgumentNullException.ThrowIfNull(callers);
        ArgumentNullException.ThrowIfNull(endpoint);
        var skew = maxClockSkew ?? DefaultMaxClockSkew;
        if (skew < TimeSpan.Zero) { throw new ArgumentOutOfRangeException(nameof(maxClockSkew), skew, "Maximum clock skew cannot be negative."); }
        _signer = signer;
        _callers = callers;
        _endpoint = endpoint;
        _localBrain = localBrain;
        _clock = timeProvider ?? TimeProvider.System;
        _maxClockSkew = skew;
        var retention = skew > TimeSpan.Zero ? skew + skew : TimeSpan.FromMinutes(1);
        _replayCache = replayCache ?? new BrainEnvelopeReplayCache(retentionWindow: retention);
    }

    public bool IsRemote(BrainId brain)
        => _endpoint.IsRemote(brain)
            ?? (_localBrain is { } local && !brain.IsSystem && brain != local);

    public Task<JsonElement?> InvokeRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default)
        => SendAsync(target, call, oneWay: false, cancellationToken);

    public async Task PostRemoteAsync(NeuronId target, RuntimeInvocation call, CancellationToken cancellationToken = default)
    {
        _ = await SendAsync(target, call, oneWay: true, cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonElement?> SendAsync(NeuronId target, RuntimeInvocation call, bool oneWay, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        var caller = _callers.Current ?? throw new UnauthorizedAccessException($"Remote call {call.Contract}.{call.Method} on {target}: no caller is established.");
        var person = caller.For ?? throw new UnauthorizedAccessException($"Remote call {call.Contract}.{call.Method} on {target}: caller has no person account.");
        var senderBrain = _localBrain ?? caller.Brain;
        var recipientKeys = await _endpoint.GetRecipientKeysAsync(target.Brain, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No public keys are known for remote brain '{target.Brain.Value}'.");
        var sentAtUtc = _clock.GetUtcNow();
        var messageId = Guid.NewGuid().ToString("N");
        var requestEnvelope = await SealOutboundAsync(target, call, oneWay, caller, person, senderBrain, recipientKeys, messageId, sentAtUtc, cancellationToken).ConfigureAwait(false);
        if (oneWay && _endpoint.SupportsOneWay) { await _endpoint.SendOneWayAsync(requestEnvelope, cancellationToken).ConfigureAwait(false); return null; }
        var replyEnvelope = await _endpoint.SendAndWaitReplyAsync(requestEnvelope, cancellationToken).ConfigureAwait(false);
        return await UnwrapReplyAsync(replyEnvelope, target.Brain, senderBrain, messageId, recipientKeys, cancellationToken).ConfigureAwait(false);
    }

    private async Task<BrainEnvelope> SealOutboundAsync(
        NeuronId target, RuntimeInvocation call, bool oneWay, Caller caller, Actor.Person person,
        BrainId senderBrain, BrainPublicKeys recipientKeys, string messageId, DateTimeOffset sentAtUtc, CancellationToken ct)
    {
        RemoteViaProvenance? viaProvenance = null;
        if (caller.Via is { } via)
        {
            var viaLifetime = _maxClockSkew > TimeSpan.Zero ? _maxClockSkew : TimeSpan.FromMinutes(1);
            if (viaLifetime > RemoteViaProvenanceSigner.MaxLifetime) { viaLifetime = RemoteViaProvenanceSigner.MaxLifetime; }
            viaProvenance = await RemoteViaProvenanceSigner.SignAsync(via, senderBrain, target, person.Account, sentAtUtc, sentAtUtc + viaLifetime, _signer, ct).ConfigureAwait(false);
        }
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(new RemoteInvocationRequest(target, call, person.Account, person.Principal, caller.Brain, oneWay, viaProvenance), BrainRelayJsonContext.Default.RemoteInvocationRequest);
        var envelope = await BrainEnvelopeSealer.SealAsync(senderBrain, target.Brain, messageId, plaintext, _signer, recipientKeys, sentAtUtc: sentAtUtc, oneWay: oneWay, ct: ct).ConfigureAwait(false);
        return _endpoint.IncludeSenderPublicKeys(target, call, caller)
            ? envelope with { SenderPublicKeys = await _signer.GetPublicKeysAsync(senderBrain, ct).ConfigureAwait(false) } : envelope;
    }

    private async Task<JsonElement?> UnwrapReplyAsync(
        BrainEnvelope replyEnvelope, BrainId targetBrain, BrainId senderBrain, string messageId, BrainPublicKeys recipientKeys, CancellationToken ct)
    {
        if (replyEnvelope.From != targetBrain || replyEnvelope.To != senderBrain || !string.Equals(replyEnvelope.ReplyToMessageId, messageId, StringComparison.Ordinal))
        {
            throw new CryptographicException("Remote reply envelope metadata does not match the outgoing request.");
        }
        var now = _clock.GetUtcNow();
        ValidateFreshnessAndReplayPrecheck(replyEnvelope, now, _maxClockSkew, _replayCache);
        var replyPlaintext = await BrainEnvelopeSealer.OpenAsync(replyEnvelope, _signer, recipientKeys, ct).ConfigureAwait(false);
        if (!_replayCache.TryAccept(replyEnvelope.From, replyEnvelope.MessageId, now))
        {
            throw new CryptographicException("Duplicate reply BrainEnvelope MessageId detected (replay rejected).");
        }
        var response = JsonSerializer.Deserialize(replyPlaintext, BrainRelayJsonContext.Default.RemoteInvocationResponse)
            ?? throw new InvalidDataException("Remote reply payload was null.");
        if (response.ErrorType is not null) { ThrowRemoteError(response.ErrorType, response.ErrorMessage); }
        return response.Result;
    }

    internal static void ValidateFreshnessAndReplayPrecheck(
        BrainEnvelope envelope,
        DateTimeOffset nowUtc,
        TimeSpan maxClockSkew,
        BrainEnvelopeReplayCache replayCache)
    {
        if (string.IsNullOrWhiteSpace(envelope.MessageId))
        {
            throw new CryptographicException("BrainEnvelope MessageId must be non-empty.");
        }

        if (envelope.SentAtUtc is not { } sentAt || !BrainEnvelopeReceiver.IsWithinClockSkew(sentAt, nowUtc, maxClockSkew))
        {
            throw new CryptographicException("BrainEnvelope timestamp is missing or outside the allowed clock skew window.");
        }

        if (replayCache.Contains(envelope.From, envelope.MessageId, nowUtc))
        {
            throw new CryptographicException($"Duplicate BrainEnvelope message '{envelope.MessageId}' from '{envelope.From.Value}' rejected as replay.");
        }
    }

    private static void ThrowRemoteError(string errorType, string? message)
    {
        var text = message ?? errorType;
        throw errorType switch
        {
            nameof(UnauthorizedAccessException) => new UnauthorizedAccessException(text),
            nameof(ArgumentException) => new ArgumentException(text),
            nameof(InvalidOperationException) => new InvalidOperationException(text),
            nameof(BindingException) => new BindingException(text),
            nameof(CryptographicException) => new CryptographicException(text),
            _ => new InvalidOperationException($"{errorType}: {text}"),
        };
    }
}
