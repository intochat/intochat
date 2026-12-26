using IntoChat.Sdk.Identity.Keys;
using IntoChat.Invocation;
using System.Buffers;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.Identity.Relay;

public static class GenesisBrainId
{
    public const string Prefix = "b1-";
    public const int MinEncodedLength = 16;
    public const int MaxEncodedLength = 128;

    private static readonly SearchValues<char> Base32LowerChars =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyz234567");

    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        var payload = value.AsSpan(Prefix.Length);
        if (payload.Length < MinEncodedLength || payload.Length > MaxEncodedLength)
        {
            return false;
        }

        return !payload.ContainsAnyExcept(Base32LowerChars);
    }

    public static bool TryValidate(string? value, out BrainId brainId)
    {
        if (IsValid(value))
        {
            brainId = new BrainId(value!);
            return true;
        }

        brainId = default;
        return false;
    }
}

public readonly record struct BrainDid
{
    public const string Prefix = "did:brain:";

    public string Value { get; }

    [JsonConstructor]
    public BrainDid(string value)
    {
        if (!IsValid(value))
        {
            throw new ArgumentException("A BrainDid must start with 'did:brain:' followed by a valid genesis BrainId.", nameof(value));
        }

        Value = value;
    }

    public static BrainDid FromBrainId(BrainId brainId)
    {
        if (!GenesisBrainId.IsValid(brainId.Value))
        {
            throw new ArgumentException("BrainId must be a valid colon-free b1-<base32> identifier.", nameof(brainId));
        }

        return new BrainDid(string.Concat(Prefix, brainId.Value));
    }

    public static bool IsValid(string? value)
    {
        if (string.IsNullOrEmpty(value) || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        return GenesisBrainId.IsValid(value[Prefix.Length..]);
    }

    public static bool TryParse(string? value, out BrainDid did)
    {
        if (IsValid(value))
        {
            did = new BrainDid(value!);
            return true;
        }

        did = default;
        return false;
    }

    public BrainId ToBrainId() => new(Value[Prefix.Length..]);

    public override string ToString() => Value ?? string.Empty;
}

public sealed record KeyRotationLink(
    BrainId BrainId,
    long SequenceNumber,
    byte[] PreviousLinkHash,
    byte[] ActiveSigningPublicKey,
    byte[] NextKeyCommitmentHash,
    DateTimeOffset RotatedAtUtc,
    byte[] Signature);

public sealed record BrainIdentityProof(
    BrainId BrainId,
    BrainDid Did,
    byte[] GenesisPublicKey,
    byte[] ActiveSigningPublicKey,
    byte[] NextKeyCommitmentHash,
    KeyRotationLink[] RotationChain,
    byte[] ChallengeNonce,
    DateTimeOffset IssuedAtUtc,
    byte[] Signature);
