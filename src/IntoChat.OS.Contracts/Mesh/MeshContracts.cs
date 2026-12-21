using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace DigitalBrain.Capabilities.Mesh;

public readonly record struct ShardCid
{
    public const int HexLength = 64;

    public string Value { get; }

    [JsonConstructor]
    public ShardCid(string value)
    {
        if (!IsValidHex(value))
        {
            throw new ArgumentException("A ShardCid must be a 64-character lowercase hexadecimal SHA-256 digest.", nameof(value));
        }

        Value = value;
    }

    public static ShardCid Compute(ReadOnlySpan<byte> ciphertext)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(ciphertext, hash);
        return new ShardCid(Convert.ToHexStringLower(hash));
    }

    public static ShardCid Parse(string value) => new(value);

    public static bool TryParse(string? value, out ShardCid cid)
    {
        if (IsValidHex(value))
        {
            cid = new ShardCid(value!);
            return true;
        }

        cid = default;
        return false;
    }

    public static bool IsValidHex(string? value)
    {
        if (value is null || value.Length != HexLength)
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            var isHex = (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'f');
            if (!isHex)
            {
                return false;
            }
        }

        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}

public static class MeshScopes
{
    public const string ShardReadWrite = "mesh.shard.rw";
    public const string ShardRead = "mesh.shard.read";
    public const string EnvelopeRelay = "mesh.envelope.relay";
    public const string ComputeEmbed = "mesh.compute.embed";
    public const string ComputeLlm = "mesh.compute.llm";
    public const string OwnerEdgeTunnel = "mesh.owner.edge";
}

public sealed record PeerCapabilityGrant(
    string GrantId,
    string IssuerBrainId,
    byte[] IssuerPublicKeySpki,
    string SubjectPeerId,
    byte[] SubjectPublicKeySpki,
    string[] AllowedScopes,
    long MaxStorageBytes,
    int MaxRequestsPerMinute,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    long RevocationEpoch,
    byte[] IssuerSignature);

public sealed record EncryptedBrainManifest(
    string BrainId,
    long Sequence,
    string[] OrderedShardCids,
    long TotalCiphertextBytes,
    DateTimeOffset CreatedAtUtc,
    byte[] OwnerPublicKeySpki,
    byte[] OwnerSignature);

public sealed record MeshComputeRequest(
    string RequestId,
    string Scope,
    string ModelHint,
    string[] Inputs,
    int MaxTokens = 512);

public sealed record MeshComputeResponse(
    string RequestId,
    string OutputText,
    float[][]? Embeddings,
    int TokensUsed,
    int? PromptTokens = null,
    int? CompletionTokens = null);

public sealed record MeshComputeStreamDelta(
    string RequestId,
    string? TextDelta,
    bool Done,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    bool PreemptedByOwner = false);

public sealed record ConfidentialAttestationChallenge(byte[] Nonce32);

public sealed record ConfidentialEnclaveQuoteBundle(
    string CpuTeeKind,
    byte[] CpuAttestationReport,
    byte[][] CpuCertChainDer,
    string GpuTeeKind,
    byte[] GpuSpdmMeasurementQuote,
    byte[][] GpuCertChainDer,
    string ExpectedDmVerityRootHash,
    byte[] BoundServerMtlsSpki);

public interface IMeshQuoteCollector
{
    Task<ConfidentialEnclaveQuoteBundle> CollectQuoteAsync(
        ConfidentialAttestationChallenge challenge,
        CancellationToken ct = default);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PeerCapabilityGrant))]
[JsonSerializable(typeof(EncryptedBrainManifest))]
[JsonSerializable(typeof(MeshComputeRequest))]
[JsonSerializable(typeof(MeshComputeResponse))]
[JsonSerializable(typeof(MeshComputeStreamDelta))]
[JsonSerializable(typeof(ConfidentialAttestationChallenge))]
[JsonSerializable(typeof(ConfidentialEnclaveQuoteBundle))]
[JsonSerializable(typeof(DigitalBrain.Invocation.BrainEnvelope))]
public sealed partial class MeshJsonContext : JsonSerializerContext;
