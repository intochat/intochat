using System.Security.Cryptography;
using System.Text;

namespace IntoChat.Mesh.Domain;

public sealed class SharedSpaceCoordinator
{
    public sealed record WrappedMemberSpaceKey(
        string SpaceId, int Epoch, string MemberId, byte[] EphemeralSenderSpki, byte[] Nonce, byte[] Tag, byte[] Ciphertext);

    public static (byte[] SpaceKey32, IReadOnlyList<WrappedMemberSpaceKey> Invites) CreateOrRotateSpaceKey(
        string spaceId, int epoch, IReadOnlyList<(string MemberId, byte[] RecipientEcdhSpki)> members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(spaceId);
        ArgumentNullException.ThrowIfNull(members);
        var spaceKey = RandomNumberGenerator.GetBytes(32);
        var invites = new List<WrappedMemberSpaceKey>(members.Count);
        foreach (var (memberId, recipientSpki) in members)
        {
            invites.Add(WrapForMember(spaceId, epoch, memberId, recipientSpki, spaceKey));
        }

        return (spaceKey, invites);
    }

    private static WrappedMemberSpaceKey WrapForMember(string spaceId, int epoch, string memberId, byte[] recipientSpki, byte[] spaceKey)
    {
        using var senderEphemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var recipientPub = ECDiffieHellman.Create();
        recipientPub.ImportSubjectPublicKeyInfo(recipientSpki, out _);
        var senderSpki = senderEphemeral.ExportSubjectPublicKeyInfo();
        var info = Encoding.UTF8.GetBytes($"ic-shared-space-mls-v1|{spaceId}|{epoch}|{memberId}");
        var wrapKey = DeriveWrapKey(senderEphemeral.DeriveRawSecretAgreement(recipientPub.PublicKey), senderSpki, info);
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[32];
            using var aes = new AesGcm(wrapKey, 16);
            aes.Encrypt(nonce, spaceKey, cipher, tag, associatedData: info);
            return new WrappedMemberSpaceKey(spaceId, epoch, memberId, senderSpki, nonce, tag, cipher);
        }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    public static byte[] UnwrapSpaceKey(WrappedMemberSpaceKey invite, ECDiffieHellman memberPrivateKey)
    {
        ArgumentNullException.ThrowIfNull(invite);
        ArgumentNullException.ThrowIfNull(memberPrivateKey);
        using var senderPub = ECDiffieHellman.Create();
        senderPub.ImportSubjectPublicKeyInfo(invite.EphemeralSenderSpki, out _);
        var info = Encoding.UTF8.GetBytes($"ic-shared-space-mls-v1|{invite.SpaceId}|{invite.Epoch}|{invite.MemberId}");
        var wrapKey = DeriveWrapKey(memberPrivateKey.DeriveRawSecretAgreement(senderPub.PublicKey), invite.EphemeralSenderSpki, info);
        try
        {
            var plain = new byte[invite.Ciphertext.Length];
            using var aes = new AesGcm(wrapKey, 16);
            aes.Decrypt(invite.Nonce, invite.Ciphertext, invite.Tag, plain, associatedData: info);
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(wrapKey); }
    }

    private static byte[] DeriveWrapKey(byte[] sharedZ, byte[] salt, byte[] info)
    {
        try { return HKDF.DeriveKey(HashAlgorithmName.SHA256, sharedZ, 32, salt: salt, info: info); }
        finally { CryptographicOperations.ZeroMemory(sharedZ); }
    }
}
