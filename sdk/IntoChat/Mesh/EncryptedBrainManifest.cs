using System.Text.Json.Serialization;

namespace IntoChat.Capabilities.Mesh;

public sealed class MeshQuotaExceededException(string message) : InvalidOperationException(message);

public sealed class MeshManifestSequenceConflictException(long existingSequence, long attemptedSequence)
    : InvalidOperationException($"Manifest sequence {attemptedSequence} must be strictly greater than existing sequence {existingSequence}.")
{
    public long ExistingSequence { get; } = existingSequence;
    public long AttemptedSequence { get; } = attemptedSequence;
}

public sealed record EncryptedBrainManifest(
    string BrainId,
    long Sequence,
    string[] OrderedShardCids,
    long TotalCiphertextBytes,
    DateTimeOffset CreatedAtUtc,
    byte[] OwnerPublicKeySpki,
    byte[] OwnerSignature);

public interface IMeshShardStore
{
    ValueTask PutShardAsync(string ownerScopeId, ShardCid cid, ReadOnlyMemory<byte> ciphertext, long quotaBytes, CancellationToken ct = default);
    ValueTask<byte[]?> GetShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<bool> HasShardAsync(string ownerScopeId, ShardCid cid, CancellationToken ct = default);
    ValueTask<long> GetUsedBytesAsync(string ownerScopeId, CancellationToken ct = default);
    ValueTask PutManifestAsync(string ownerScopeId, EncryptedBrainManifest manifest, CancellationToken ct = default);
    ValueTask<EncryptedBrainManifest?> GetManifestAsync(string ownerScopeId, string brainId, CancellationToken ct = default);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EncryptedBrainManifest))]
[JsonSerializable(typeof(IntoChat.Invocation.BrainEnvelope))]
public sealed partial class MeshJsonContext : JsonSerializerContext;
