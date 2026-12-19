using System.Text.Json.Serialization;

namespace DigitalBrain.Invocation;

public sealed record BrainPublicKeys(byte[] SigningKey, byte[] ExchangeKey)
{
    public bool Matches(BrainPublicKeys? other)
        => other is not null
            && SigningKey.AsSpan().SequenceEqual(other.SigningKey)
            && ExchangeKey.AsSpan().SequenceEqual(other.ExchangeKey);
}

public sealed record BrainEnvelope(
    BrainId From,
    BrainId To,
    byte[] Ciphertext,
    byte[] Signature,
    string MessageId,
    string? ReplyToMessageId = null,
    byte[]? EphemeralPublicKey = null,
    byte[]? Nonce = null,
    byte[]? Tag = null,
    DateTimeOffset? SentAtUtc = null,
    bool OneWay = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BrainPublicKeys? SenderPublicKeys = null);

public sealed record FriendCodeBundle(
    string CodeHash,
    BrainId BrainId,
    byte[] SigningPublicKey,
    byte[] ExchangePublicKey,
    byte[] SelfSignature,
    string? RelayOrigin = null,
    DateTimeOffset? ExpiresAt = null)
{
    public BrainPublicKeys ToPublicKeys() => new(SigningPublicKey, ExchangePublicKey);
}

public sealed record ResolveFriendCodeRequest(string CodeHash);

public sealed record ResolveFriendCodeResponse(
    BrainId BrainId,
    byte[] SigningPublicKey,
    byte[] ExchangePublicKey,
    byte[] SelfSignature,
    string? RelayOrigin = null,
    DateTimeOffset? ExpiresAt = null);

public sealed record BrainKeyRotationProof(
    BrainId BrainId,
    BrainPublicKeys PreviousKeys,
    BrainPublicKeys NewKeys,
    DateTimeOffset RotatedAtUtc,
    byte[] Signature);
