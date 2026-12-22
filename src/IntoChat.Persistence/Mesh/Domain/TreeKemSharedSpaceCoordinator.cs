using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Mesh.Domain;

public sealed record TreeKemEpochUpdate(
    string SpaceId,
    long Epoch,
    string CommitOperation,
    string TargetMemberId,
    IReadOnlyList<string> ActiveMembers,
    byte[] TreeHash);

public sealed record TreeKemSealedMessage(
    string SpaceId,
    long Epoch,
    string SenderMemberId,
    byte[] Nonce,
    byte[] Tag,
    byte[] Ciphertext);

public sealed class TreeKemSharedSpaceCoordinator
{
    private const int KeyLength = 32;
    private const int NonceLength = 12;
    private const int TagLength = 16;

    private readonly SortedDictionary<string, byte[]> _memberLeaves = new(StringComparer.Ordinal);
    private byte[] _epochSecret;

    public string SpaceId { get; }
    public long Epoch { get; private set; }
    public IReadOnlyCollection<string> ActiveMembers => _memberLeaves.Keys;

    public TreeKemSharedSpaceCoordinator(string spaceId, string founderMemberId, byte[]? founderLeafSeed = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spaceId);
        ArgumentException.ThrowIfNullOrWhiteSpace(founderMemberId);
        SpaceId = spaceId;
        Epoch = 0;
        _memberLeaves[founderMemberId] = CloneOrGenerateSeed(founderLeafSeed);
        _epochSecret = RandomNumberGenerator.GetBytes(KeyLength);
        _ = RatchetEpochSecret("init", founderMemberId, RandomNumberGenerator.GetBytes(KeyLength));
    }

    public TreeKemEpochUpdate AddMember(string memberId, byte[]? leafSeed = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if (_memberLeaves.ContainsKey(memberId))
        {
            throw new InvalidOperationException($"Member '{memberId}' is already in space '{SpaceId}'.");
        }

        _memberLeaves[memberId] = CloneOrGenerateSeed(leafSeed);
        Epoch++;
        var treeHash = RatchetEpochSecret("add", memberId, RandomNumberGenerator.GetBytes(KeyLength));
        return new TreeKemEpochUpdate(SpaceId, Epoch, "add", memberId, [.. _memberLeaves.Keys], treeHash);
    }

    public TreeKemEpochUpdate RemoveMember(string memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if (!_memberLeaves.TryGetValue(memberId, out var removedLeaf))
        {
            throw new InvalidOperationException($"Member '{memberId}' is not in space '{SpaceId}'.");
        }

        CryptographicOperations.ZeroMemory(removedLeaf);
        _ = _memberLeaves.Remove(memberId);
        Epoch++;
        var freshCommitEntropy = RandomNumberGenerator.GetBytes(KeyLength);
        var treeHash = RatchetEpochSecret("remove", memberId, freshCommitEntropy, rotateFromFreshRoot: true);
        return new TreeKemEpochUpdate(SpaceId, Epoch, "remove", memberId, [.. _memberLeaves.Keys], treeHash);
    }

    public byte[] ExportEpochSecretForMember(string memberId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberId);
        if (!_memberLeaves.ContainsKey(memberId))
        {
            throw new UnauthorizedAccessException($"Member '{memberId}' is not authorized for epoch {Epoch}.");
        }

        return [.. _epochSecret];
    }

    public TreeKemSealedMessage SealGroupMessage(
        string senderMemberId,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(senderMemberId);
        if (!_memberLeaves.ContainsKey(senderMemberId))
        {
            throw new UnauthorizedAccessException($"Sender '{senderMemberId}' is not an active member.");
        }

        var messageKey = DeriveMessageKey(_epochSecret, SpaceId, Epoch, senderMemberId);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(NonceLength);
            var tag = new byte[TagLength];
            var ciphertext = new byte[plaintext.Length];
            var aad = BuildAad(SpaceId, Epoch, senderMemberId, associatedData);
            using var aes = new AesGcm(messageKey, TagLength);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, aad);
            return new TreeKemSealedMessage(SpaceId, Epoch, senderMemberId, nonce, tag, ciphertext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(messageKey);
        }
    }

    public byte[] OpenGroupMessage(
        string recipientMemberId,
        TreeKemSealedMessage sealedMessage,
        ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(recipientMemberId);
        ArgumentNullException.ThrowIfNull(sealedMessage);
        if (!_memberLeaves.ContainsKey(recipientMemberId))
        {
            throw new UnauthorizedAccessException($"Recipient '{recipientMemberId}' is not an active member.");
        }

        if (!string.Equals(sealedMessage.SpaceId, SpaceId, StringComparison.Ordinal) || sealedMessage.Epoch != Epoch)
        {
            throw new CryptographicException($"Message epoch {sealedMessage.Epoch} does not match current epoch {Epoch}.");
        }

        return OpenGroupMessageWithEpochSecret(_epochSecret, sealedMessage, associatedData);
    }

    public static byte[] OpenGroupMessageWithEpochSecret(
        ReadOnlySpan<byte> epochSecret,
        TreeKemSealedMessage sealedMessage,
        ReadOnlySpan<byte> associatedData = default)
    {
        ArgumentNullException.ThrowIfNull(sealedMessage);
        var messageKey = DeriveMessageKey(epochSecret, sealedMessage.SpaceId, sealedMessage.Epoch, sealedMessage.SenderMemberId);
        try
        {
            var plaintext = new byte[sealedMessage.Ciphertext.Length];
            var aad = BuildAad(sealedMessage.SpaceId, sealedMessage.Epoch, sealedMessage.SenderMemberId, associatedData);
            using var aes = new AesGcm(messageKey, TagLength);
            aes.Decrypt(sealedMessage.Nonce, sealedMessage.Ciphertext, sealedMessage.Tag, plaintext, aad);
            return plaintext;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(messageKey);
        }
    }

    private byte[] RatchetEpochSecret(string operation, string targetMemberId, byte[] commitEntropy, bool rotateFromFreshRoot = false)
    {
        var treeHash = ComputeTreeHash();
        var ikm = rotateFromFreshRoot ? commitEntropy : CombineBytes(_epochSecret, commitEntropy);
        var info = Encoding.UTF8.GetBytes($"mls-1.0-treekem|{SpaceId}|{Epoch}|{operation}|{targetMemberId}");
        var nextSecret = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, KeyLength, salt: treeHash, info: info);
        CryptographicOperations.ZeroMemory(_epochSecret);
        CryptographicOperations.ZeroMemory(commitEntropy);
        if (!rotateFromFreshRoot)
        {
            CryptographicOperations.ZeroMemory(ikm);
        }

        _epochSecret = nextSecret;
        return treeHash;
    }

    private byte[] ComputeTreeHash()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (memberId, leaf) in _memberLeaves)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(memberId));
            hash.AppendData(leaf);
        }

        return hash.GetHashAndReset();
    }

    private static byte[] DeriveMessageKey(ReadOnlySpan<byte> epochSecret, string spaceId, long epoch, string senderMemberId)
    {
        var info = Encoding.UTF8.GetBytes($"mls-1.0-msg|{spaceId}|{epoch}|{senderMemberId}");
        var output = new byte[KeyLength];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, epochSecret, output.AsSpan(), default, info.AsSpan());
        return output;
    }

    private static byte[] BuildAad(string spaceId, long epoch, string senderMemberId, ReadOnlySpan<byte> extraAad)
    {
        var prefix = Encoding.UTF8.GetBytes($"{spaceId}|{epoch}|{senderMemberId}");
        if (extraAad.IsEmpty)
        {
            return prefix;
        }

        var combined = new byte[prefix.Length + extraAad.Length];
        prefix.CopyTo(combined, 0);
        extraAad.CopyTo(combined.AsSpan(prefix.Length));
        return combined;
    }

    private static byte[] CloneOrGenerateSeed(byte[]? seed)
        => seed is { Length: > 0 } ? [.. seed] : RandomNumberGenerator.GetBytes(KeyLength);

    private static byte[] CombineBytes(byte[] first, byte[] second)
    {
        var combined = new byte[first.Length + second.Length];
        first.CopyTo(combined, 0);
        second.CopyTo(combined, first.Length);
        return combined;
    }
}
