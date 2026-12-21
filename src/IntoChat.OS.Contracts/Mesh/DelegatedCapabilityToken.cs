namespace DigitalBrain.Capabilities.Mesh;

public sealed record DelegatedCapabilityToken(
    ShardCid TokenCid,
    ShardCid? ParentTokenCid,
    BrainId IssuerBrainId,
    BrainId AudienceBrainId,
    BrainId VerifierBrainId,
    string[] AllowedScopes,
    TimeSpan MaxTokenTtl,
    long RevocationEpoch,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    byte[] IssuerSignature);
