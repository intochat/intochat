using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace DigitalBrain.Capabilities.Mesh;

/// <summary>
/// Content-addressed identifier (<c>SHA-256</c> lowercase hex, 64 characters) of an encrypted Mesh shard.
/// Strictly validated so it can never carry path separators or traversal sequences.
/// </summary>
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

/// <summary>
/// Capability scopes granted by a brain owner to a Mesh peer (Friend's PC, NAS, or Cloud replica).
/// </summary>
public static class MeshScopes
{
    public const string ShardReadWrite = "mesh.shard.rw";
    public const string ShardRead = "mesh.shard.read";
    public const string EnvelopeRelay = "mesh.envelope.relay";
    public const string ComputeEmbed = "mesh.compute.embed";
    public const string ComputeLlm = "mesh.compute.llm";
    public const string OwnerEdgeTunnel = "mesh.owner.edge";
}

/// <summary>
/// Stateless NIST P-256 ECDSA signed capability token binding a specific peer's mTLS SPKI public key
/// to bounded scopes, byte quota, request rate, expiry, and revocation epoch.
/// </summary>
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

/// <summary>
/// Owner-signed replication manifest ordering encrypted <see cref="ShardCid"/> chunks for a brain.
/// Contains zero plaintext metadata beyond shard hashes and monotonic sequence number.
/// </summary>
public sealed record EncryptedBrainManifest(
    string BrainId,
    long Sequence,
    string[] OrderedShardCids,
    long TotalCiphertextBytes,
    DateTimeOffset CreatedAtUtc,
    byte[] OwnerPublicKeySpki,
    byte[] OwnerSignature);

/// <summary>
/// Opt-in sandboxed compute request sent over the Mesh when explicitly granted <c>mesh.compute.*</c>.
/// </summary>
public sealed record MeshComputeRequest(
    string RequestId,
    string Scope,
    string ModelHint,
    string[] Inputs,
    int MaxTokens = 512);

/// <summary>
/// Result returned from a sandboxed Mesh compute peer.
/// </summary>
public sealed record MeshComputeResponse(
    string RequestId,
    string OutputText,
    float[][]? Embeddings,
    int TokensUsed,
    int? PromptTokens = null,
    int? CompletionTokens = null);

/// <summary>
/// Token-by-token NDJSON streaming frame returned from <c>POST /mesh/v1/compute/stream</c> for &lt;40ms TTFT generation.
/// </summary>
public sealed record MeshComputeStreamDelta(
    string RequestId,
    string? TextDelta,
    bool Done,
    int? PromptTokens = null,
    int? CompletionTokens = null,
    bool PreemptedByOwner = false);

/// <summary>
/// Pre-flight 32-byte random challenge issued to <c>POST /mesh/v1/attestation/quote</c> before sending any prompt or shard.
/// </summary>
public sealed record ConfidentialAttestationChallenge(byte[] Nonce32);

/// <summary>
/// Dual-silicon Confidential Cloud hardware attestation bundle combining CPU TEE evidence (<c>amd-sev-snp</c> or <c>intel-tdx</c>)
/// and GPU Confidential Computing SPDM evidence (<c>nvidia-cc-h200</c> or <c>nvidia-cc-b200</c>) bound to the TLS 1.3 peer SPKI.
/// </summary>
public sealed record ConfidentialEnclaveQuoteBundle(
    string CpuTeeKind,
    byte[] CpuAttestationReport,
    byte[][] CpuCertChainDer,
    string GpuTeeKind,
    byte[] GpuSpdmMeasurementQuote,
    byte[][] GpuCertChainDer,
    string ExpectedDmVerityRootHash,
    byte[] BoundServerMtlsSpki);

/// <summary>
/// Enclave-side hardware quote collection port invoked by <c>POST /mesh/v1/attestation/quote</c>.
/// </summary>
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
public sealed partial class MeshJsonContext : JsonSerializerContext;
