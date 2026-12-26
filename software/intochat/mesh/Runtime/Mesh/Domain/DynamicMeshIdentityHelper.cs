using IntoChat.Sdk.Cloud.Mesh;
using System.Security.Cryptography;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;

namespace IntoChat.Software.Mesh.Runtime.Mesh.Domain;

internal static class DynamicMeshIdentityHelper
{
    private const string Base32Alphabet = "abcdefghijklmnopqrstuvwxyz234567";

    public static BrainId DeriveGenesisBrainId(ReadOnlySpan<byte> publicKeySpki)
    {
        var hash = SHA256.HashData(publicKeySpki);
        var encoded = EncodeBase32Lower(hash);
        return new BrainId(string.Concat(GenesisBrainId.Prefix, encoded));
    }

    public static bool VerifyIdentityProof(BrainIdentityProof proof)
    {
        if (proof is null
            || !GenesisBrainId.IsValid(proof.BrainId.Value)
            || proof.Did != BrainDid.FromBrainId(proof.BrainId)
            || proof.GenesisPublicKey is not { Length: > 0 }
            || proof.ActiveSigningPublicKey is not { Length: > 0 })
        {
            return false;
        }

        return VerifyRotationChain(proof);
    }

    private static bool VerifyRotationChain(BrainIdentityProof proof)
    {
        var chain = proof.RotationChain;
        if (chain is null || chain.Length == 0)
        {
            return CryptographicOperations.FixedTimeEquals(proof.GenesisPublicKey, proof.ActiveSigningPublicKey);
        }

        var expectedPrevHash = SHA256.HashData(proof.GenesisPublicKey);
        for (var i = 0; i < chain.Length; i++)
        {
            var link = chain[i];
            if (link.BrainId != proof.BrainId
                || link.SequenceNumber != i + 1
                || link.Signature is not { Length: > 0 }
                || !CryptographicOperations.FixedTimeEquals(link.PreviousLinkHash, expectedPrevHash))
            {
                return false;
            }

            expectedPrevHash = SHA256.HashData(link.ActiveSigningPublicKey);
        }

        return CryptographicOperations.FixedTimeEquals(chain[^1].ActiveSigningPublicKey, proof.ActiveSigningPublicKey);
    }

    private static string EncodeBase32Lower(ReadOnlySpan<byte> data)
    {
        var chars = new char[(data.Length * 8 + 4) / 5];
        var buffer = 0;
        var bitsLeft = 0;
        var idx = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                chars[idx++] = Base32Alphabet[(buffer >> bitsLeft) & 31];
            }
        }

        if (bitsLeft > 0)
        {
            chars[idx++] = Base32Alphabet[(buffer << (5 - bitsLeft)) & 31];
        }

        return new string(chars, 0, idx);
    }
}
