using System.Text.Json.Serialization;

namespace DigitalBrain.Invocation;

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
