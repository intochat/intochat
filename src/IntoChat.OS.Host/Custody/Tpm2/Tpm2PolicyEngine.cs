using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

internal static class Tpm2PolicyEngine
{
    internal static byte[] ComputeExpectedPolicyDigest(
        Tpm2DeviceClient client,
        Tpm2PcrPolicy policy,
        IReadOnlyDictionary<int, byte[]>? rawPcrValuesOverride)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var currentDigest = new byte[32];

        if (policy.RawPcrIndices is { Length: > 0 } rawIndices)
        {
            var pcrs = rawPcrValuesOverride ?? client.ReadPcrsSha256(rawIndices);
            currentDigest = ExtendPolicyPcrDigest(currentDigest, rawIndices, pcrs);
        }

        if (policy.AuthorizedSignerPublicKeySpki is { Length: > 0 } signerSpki)
        {
            currentDigest = ExtendPolicyAuthorizeDigest(currentDigest, signerSpki, policy.PolicyRef ?? []);
        }

        return currentDigest;
    }

    internal static (byte[] ApprovedSubPolicyDigest, byte[] SignatureDer) SignAuthorizedUkiPcrPolicy(
        ECDsa pcrSigningKey,
        ReadOnlySpan<int> ukiPcrIndices,
        IReadOnlyDictionary<int, byte[]> expectedUkiPcrValues,
        ReadOnlySpan<byte> policyRef)
    {
        ArgumentNullException.ThrowIfNull(pcrSigningKey);
        var subPolicy = ExtendPolicyPcrDigest(new byte[32], ukiPcrIndices, expectedUkiPcrValues);
        var aHashInput = new byte[subPolicy.Length + policyRef.Length];
        subPolicy.CopyTo(aHashInput, 0);
        policyRef.CopyTo(aHashInput.AsSpan(subPolicy.Length));

        var derSig = pcrSigningKey.SignData(aHashInput, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return (subPolicy, derSig);
    }

    internal static void SatisfyPolicySession(Tpm2DeviceClient client, TpmHandle policySession, Tpm2PcrPolicy policy)
    {
        if (policy.RawPcrIndices is { Length: > 0 } rawIndices)
        {
            ExecutePolicyPcr(client, policySession, rawIndices);
        }

        if (policy.AuthorizedSignerPublicKeySpki is not { Length: > 0 } signerSpki)
        {
            return;
        }

        if (policy.SignedUkiPcrIndices is not { Length: > 0 } ukiIndices || policy.SignedUkiPolicyDigestSignatureDer is not { Length: > 0 } sigDer)
        {
            throw new Tpm2CustodyException(
                Tpm2DiagnosticCode.PolicyFail,
                "Signed PCR 11 UKI authorization requires SignedUkiPcrIndices and SignedUkiPolicyDigestSignatureDer.");
        }

        ExecuteSignedUkiAuthorization(client, policySession, signerSpki, ukiIndices, sigDer, policy.PolicyRef ?? []);
    }

    private static void ExecuteSignedUkiAuthorization(
        Tpm2DeviceClient client,
        TpmHandle policySession,
        byte[] signerSpki,
        int[] ukiIndices,
        byte[] sigDer,
        byte[] policyRef)
    {
        var approvedPolicy = ExtendPolicyPcrDigest(new byte[32], ukiIndices, client.ReadPcrsSha256(ukiIndices));
        var aHash = ComputeAuthorizedPolicyHash(approvedPolicy, policyRef);
        var (keyHandle, keyName) = LoadExternalEccP256PublicKey(client, signerSpki);
        byte[] ticket;
        try { ticket = VerifyEcdsaSignature(client, keyHandle, aHash, sigDer); }
        finally { client.FlushContext(keyHandle); }
        ExecutePolicyAuthorize(client, policySession, approvedPolicy, policyRef, keyName, ticket);
    }

    private static byte[] ExtendPolicyAuthorizeDigest(byte[] currentDigest, ReadOnlySpan<byte> signerSpki, byte[] policyRef)
    {
        var keyName = ComputeEccP256PublicNameFromSpki(signerSpki);
        Span<byte> step1 = stackalloc byte[32 + 4 + keyName.Length];
        currentDigest.CopyTo(step1);
        BinaryPrimitives.WriteUInt32BigEndian(step1[32..36], Tpm2DeviceClient.CcPolicyAuthorize);
        keyName.CopyTo(step1[36..]);
        var intermediate = SHA256.HashData(step1);

        var step2 = new byte[32 + policyRef.Length];
        intermediate.CopyTo(step2, 0);
        policyRef.CopyTo(step2, 32);
        return SHA256.HashData(step2);
    }

    private static byte[] ComputeAuthorizedPolicyHash(byte[] approvedPolicy, byte[] policyRef)
    {
        var input = new byte[approvedPolicy.Length + policyRef.Length];
        approvedPolicy.CopyTo(input, 0);
        policyRef.CopyTo(input.AsSpan(approvedPolicy.Length));
        return SHA256.HashData(input);
    }

    private static void ExecutePolicyAuthorize(
        Tpm2DeviceClient client,
        TpmHandle policySession,
        byte[] approvedPolicy,
        byte[] policyRef,
        byte[] keyName,
        byte[] ticket)
    {
        var writer = new TpmBufferWriter(512);
        writer.WriteUInt32(policySession.Value);
        writer.WriteTPM2B(approvedPolicy);
        writer.WriteTPM2B(policyRef);
        writer.WriteTPM2B(keyName);
        writer.WriteBytes(ticket);
        _ = client.ExecuteCommand(Tpm2DeviceClient.TagNoSessions, Tpm2DeviceClient.CcPolicyAuthorize, writer.WrittenSpan, "TPM2_PolicyAuthorize");
    }

    private static void ExecutePolicyPcr(Tpm2DeviceClient client, TpmHandle policySession, ReadOnlySpan<int> pcrIndices)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(policySession.Value);
        writer.WriteUInt16(0);
        Tpm2WireProtocol.WritePcrSelectionSha256(ref writer, pcrIndices);
        _ = client.ExecuteCommand(Tpm2DeviceClient.TagNoSessions, Tpm2DeviceClient.CcPolicyPcr, writer.WrittenSpan, "TPM2_PolicyPCR");
    }

    private static (TpmHandle Handle, byte[] Name) LoadExternalEccP256PublicKey(Tpm2DeviceClient client, ReadOnlySpan<byte> spki)
    {
        var writer = new TpmBufferWriter(256);
        writer.WriteUInt16(0);
        writer.WriteTPM2B(BuildEccP256SignPublicArea(spki));
        writer.WriteUInt32(TpmHandle.RhNull.Value);

        var resp = client.ExecuteCommand(Tpm2DeviceClient.TagNoSessions, Tpm2DeviceClient.CcLoadExternal, writer.WrittenSpan, "TPM2_LoadExternal");
        var handle = BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]);
        var reader = new TpmBufferReader(resp[14..]);
        return (new TpmHandle(handle), reader.ReadTPM2B().ToArray());
    }

    private static byte[] VerifyEcdsaSignature(Tpm2DeviceClient client, TpmHandle keyHandle, ReadOnlySpan<byte> digest32, ReadOnlySpan<byte> derSignature)
    {
        var (r, s) = ParseDerEcdsaSignatureP256(derSignature);
        var writer = new TpmBufferWriter(256);
        writer.WriteUInt32(keyHandle.Value);
        writer.WriteTPM2B(digest32);
        writer.WriteUInt16(Tpm2DeviceClient.AlgEcdsa);
        writer.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        writer.WriteTPM2B(r);
        writer.WriteTPM2B(s);

        var resp = client.ExecuteCommand(Tpm2DeviceClient.TagNoSessions, Tpm2DeviceClient.CcVerifySignature, writer.WrittenSpan, "TPM2_VerifySignature");
        return resp[10..].ToArray();
    }

    private static byte[] ComputeEccP256PublicNameFromSpki(ReadOnlySpan<byte> spki)
    {
        var hash = SHA256.HashData(BuildEccP256SignPublicArea(spki));
        var name = new byte[2 + hash.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(0, 2), Tpm2DeviceClient.AlgSha256);
        hash.CopyTo(name.AsSpan(2));
        return name;
    }

    private static byte[] BuildEccP256SignPublicArea(ReadOnlySpan<byte> spki)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
        var p = ecdsa.ExportParameters(includePrivateParameters: false);

        var pub = new TpmBufferWriter(160);
        pub.WriteUInt16(Tpm2DeviceClient.AlgEcc);
        pub.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        pub.WriteUInt32(Tpm2DeviceClient.ObjSignEncrypt | Tpm2DeviceClient.ObjUserWithAuth);
        pub.WriteUInt16(0);
        pub.WriteUInt16(Tpm2DeviceClient.AlgNull);
        pub.WriteUInt16(Tpm2DeviceClient.AlgEcdsa);
        pub.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        pub.WriteUInt16(Tpm2DeviceClient.EccNistP256);
        pub.WriteUInt16(Tpm2DeviceClient.AlgNull);
        pub.WriteTPM2B(p.Q.X!);
        pub.WriteTPM2B(p.Q.Y!);
        return pub.WrittenSpan.ToArray();
    }

    private static (byte[] R, byte[] S) ParseDerEcdsaSignatureP256(ReadOnlySpan<byte> der)
    {
        var reader = new AsnReader(der.ToArray(), AsnEncodingRules.DER);
        var seq = reader.ReadSequence();
        return (NormalizeFixed32(seq.ReadIntegerBytes().Span), NormalizeFixed32(seq.ReadIntegerBytes().Span));
    }

    private static byte[] NormalizeFixed32(ReadOnlySpan<byte> integerBytes)
    {
        while (integerBytes.Length > 32 && integerBytes[0] == 0)
        {
            integerBytes = integerBytes[1..];
        }

        if (integerBytes.Length > 32)
        {
            throw new CryptographicException("ECDSA P-256 signature coordinate exceeds 32 bytes.");
        }

        var out32 = new byte[32];
        integerBytes.CopyTo(out32.AsSpan(32 - integerBytes.Length));
        return out32;
    }

    private static byte[] ExtendPolicyPcrDigest(ReadOnlySpan<byte> currentDigest32, ReadOnlySpan<int> pcrIndices, IReadOnlyDictionary<int, byte[]> pcrValues)
    {
        var sorted = pcrIndices.ToArray();
        Array.Sort(sorted);
        var concat = new byte[sorted.Length * 32];
        for (var i = 0; i < sorted.Length; i++)
        {
            if (!pcrValues.TryGetValue(sorted[i], out var val) || val.Length != 32)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Missing 32-byte SHA-256 value for PCR {sorted[i]}.");
            }

            val.CopyTo(concat.AsSpan(i * 32, 32));
        }

        var selWriter = new TpmBufferWriter(32);
        Tpm2WireProtocol.WritePcrSelectionSha256(ref selWriter, sorted);
        var selBytes = selWriter.WrittenSpan;
        var step = new byte[32 + 4 + selBytes.Length + 32];
        currentDigest32.CopyTo(step.AsSpan(0, 32));
        BinaryPrimitives.WriteUInt32BigEndian(step.AsSpan(32, 4), Tpm2DeviceClient.CcPolicyPcr);
        selBytes.CopyTo(step.AsSpan(36, selBytes.Length));
        SHA256.HashData(concat).CopyTo(step.AsSpan(36 + selBytes.Length, 32));
        return SHA256.HashData(step);
    }
}
