using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

/// <summary>
/// Zero-reflection, Native AOT-safe TCG TPM 2.0 binary command/response marshaler over <see cref="ITpm2Transport"/>.
/// Implements P-256 non-exportable primary storage keys (<c>TPMA_OBJECT_FIXEDTPM | FIXEDPARENT</c>),
/// <c>TPM2_PolicyPCR</c> (PCR 7) + <c>TPM2_PolicyAuthorize</c> (signed PCR 11 UKI) sessions,
/// <c>TPM2_Create</c> / <c>TPM2_Load</c> / <c>TPM2_Unseal</c> / <c>TPM2_FlushContext</c>, <c>TPM2_PCR_Read</c>, and <c>TPM2_PCR_Extend</c>.
/// </summary>
public sealed class Tpm2DeviceClient(ITpm2Transport transport)
{
    public const ushort TagNoSessions = 0x8001;
    public const ushort TagSessions = 0x8002;

    public const uint CcStartup = 0x00000144;
    public const uint CcCreatePrimary = 0x00000131;
    public const uint CcCreate = 0x00000153;
    public const uint CcLoad = 0x00000157;
    public const uint CcUnseal = 0x0000015E;
    public const uint CcFlushContext = 0x00000165;
    public const uint CcStartAuthSession = 0x00000176;
    public const uint CcPolicyPcr = 0x0000017F;
    public const uint CcPolicyAuthorize = 0x0000016A;
    public const uint CcPolicyGetDigest = 0x00000189;
    public const uint CcLoadExternal = 0x00000167;
    public const uint CcVerifySignature = 0x00000177;
    public const uint CcPcrRead = 0x0000017E;
    public const uint CcPcrExtend = 0x00000182;

    public const ushort AlgSha256 = 0x000B;
    public const ushort AlgAes = 0x0006;
    public const ushort AlgCfb = 0x0043;
    public const ushort AlgNull = 0x0010;
    public const ushort AlgKeyedHash = 0x0008;
    public const ushort AlgEcc = 0x0023;
    public const ushort AlgEcdsa = 0x0018;
    public const ushort EccNistP256 = 0x0003;

    public const byte SePolicy = 0x01;
    public const byte SeTrial = 0x03;

    // TPMA_OBJECT flags
    public const uint ObjFixedTpm = 1u << 1;
    public const uint ObjFixedParent = 1u << 4;
    public const uint ObjSensitiveDataOrigin = 1u << 5;
    public const uint ObjUserWithAuth = 1u << 6;
    public const uint ObjNoDa = 1u << 10;
    public const uint ObjRestricted = 1u << 16;
    public const uint ObjDecrypt = 1u << 17;
    public const uint ObjSignEncrypt = 1u << 18;

    private readonly ITpm2Transport _transport = transport ?? throw new ArgumentNullException(nameof(transport));

    public void StartupClear()
    {
        Span<byte> cmd = stackalloc byte[12];
        WriteHeader(cmd, TagNoSessions, 12, CcStartup);
        BinaryPrimitives.WriteUInt16BigEndian(cmd[10..12], 0x0000); // TPM_SU_CLEAR

        Span<byte> resp = stackalloc byte[64];
        var reply = _transport.Transmit(cmd, resp);
        var rc = ReadResponseCode(reply);
        // 0x0100 = TPM_RC_INITIALIZE (already started up on physical /dev/tpmrm0)
        if (rc != 0 && rc != 0x00000100)
        {
            throw Tpm2CustodyException.FromResponseCode(rc, "TPM2_Startup");
        }
    }

    public TpmHandle CreatePrimaryStorageKeyP256()
    {
        var writer = new TpmBufferWriter(512);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        WriteEmptyPasswordAuthArea(ref writer);

        // inSensitive (TPM2B_SENSITIVE_CREATE): userAuth=empty, data=empty
        writer.WriteUInt16(4);
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);

        // inPublic (TPM2B_PUBLIC): ECC NIST P-256 Storage Primary Key
        var pub = new TpmBufferWriter(128);
        pub.WriteUInt16(AlgEcc);
        pub.WriteUInt16(AlgSha256);
        pub.WriteUInt32(ObjFixedTpm | ObjFixedParent | ObjSensitiveDataOrigin | ObjUserWithAuth | ObjRestricted | ObjDecrypt);
        pub.WriteUInt16(0); // authPolicy empty
        pub.WriteUInt16(AlgAes);
        pub.WriteUInt16(128);
        pub.WriteUInt16(AlgCfb);
        pub.WriteUInt16(AlgNull); // scheme
        pub.WriteUInt16(EccNistP256);
        pub.WriteUInt16(AlgNull); // kdf
        pub.WriteUInt16(0); // unique X
        pub.WriteUInt16(0); // unique Y
        writer.WriteTPM2B(pub.WrittenSpan);

        writer.WriteUInt16(0); // outsideInfo
        writer.WriteUInt32(0); // creationPCR count = 0

        var resp = ExecuteCommand(TagSessions, CcCreatePrimary, writer.WrittenSpan, "TPM2_CreatePrimary");
        var objectHandle = BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]);
        return new TpmHandle(objectHandle);
    }

    public void FlushContext(TpmHandle handle)
    {
        var writer = new TpmBufferWriter(16);
        writer.WriteUInt32(handle.Value);
        _ = ExecuteCommand(TagNoSessions, CcFlushContext, writer.WrittenSpan, "TPM2_FlushContext");
    }

    public IReadOnlyDictionary<int, byte[]> ReadPcrsSha256(ReadOnlySpan<int> pcrIndices)
    {
        var result = new Dictionary<int, byte[]>(pcrIndices.Length);
        if (pcrIndices.IsEmpty)
        {
            return result;
        }

        // TPM2_PCR_Read returns up to 8 digests per call reliably; read in batches of 8.
        var sorted = pcrIndices.ToArray();
        Array.Sort(sorted);
        for (var offset = 0; offset < sorted.Length; offset += 8)
        {
            var batchLen = Math.Min(8, sorted.Length - offset);
            var batch = sorted.AsSpan(offset, batchLen);

            var writer = new TpmBufferWriter(64);
            WritePcrSelectionSha256(ref writer, batch);
            var resp = ExecuteCommand(TagNoSessions, CcPcrRead, writer.WrittenSpan, "TPM2_PCR_Read");

            var reader = new TpmBufferReader(resp[10..]);
            _ = reader.ReadUInt32(); // pcrUpdateCounter
            var selCount = reader.ReadUInt32();
            for (var s = 0; s < selCount; s++)
            {
                _ = reader.ReadUInt16(); // hashAlg
                var sizeOfSelect = reader.ReadByte();
                _ = reader.ReadBytes(sizeOfSelect);
            }

            var digestCount = reader.ReadUInt32();
            if (digestCount != batch.Length)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Expected {batch.Length} PCR digests from TPM2_PCR_Read, received {digestCount}.");
            }

            for (var i = 0; i < batch.Length; i++)
            {
                result[batch[i]] = reader.ReadTPM2B().ToArray();
            }
        }

        return result;
    }

    public void ExtendPcrSha256(int pcrIndex, ReadOnlySpan<byte> sha256Digest)
    {
        if (pcrIndex is < 0 or > 23)
        {
            throw new ArgumentOutOfRangeException(nameof(pcrIndex));
        }

        if (sha256Digest.Length != 32)
        {
            throw new ArgumentException("SHA-256 PCR digest must be 32 bytes.", nameof(sha256Digest));
        }

        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32((uint)pcrIndex);
        WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt32(1); // TPML_DIGEST_VALUES.count = 1
        writer.WriteUInt16(AlgSha256);
        writer.WriteBytes(sha256Digest);

        _ = ExecuteCommand(TagSessions, CcPcrExtend, writer.WrittenSpan, "TPM2_PCR_Extend");
    }

    /// <summary>
    /// Computes the deterministic TCG TPM 2.0 SHA-256 policy digest for <paramref name="policy"/>
    /// (verified identically by trial session or offline PCR signing).
    /// </summary>
    public byte[] ComputeExpectedPolicyDigest(Tpm2PcrPolicy policy, IReadOnlyDictionary<int, byte[]>? rawPcrValuesOverride = null)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var currentDigest = new byte[32]; // Policy session starts at 32 zero bytes

        if (policy.RawPcrIndices is { Length: > 0 } rawIndices)
        {
            var pcrs = rawPcrValuesOverride ?? ReadPcrsSha256(rawIndices);
            currentDigest = ExtendPolicyPcrDigest(currentDigest, rawIndices, pcrs);
        }

        if (policy.AuthorizedSignerPublicKeySpki is { Length: > 0 } signerSpki)
        {
            var keyName = ComputeEccP256PublicNameFromSpki(signerSpki);
            var policyRef = policy.PolicyRef ?? [];
            // TCG TPM 2.0 Part 3 section 23.16 TPM2_PolicyAuthorize digest update:
            // Step 1: policyDigest' = H(policyDigest || TPM_CC_PolicyAuthorize || keySignName)
            // Step 2: policyDigest'' = H(policyDigest' || policyRef)
            Span<byte> step1 = stackalloc byte[32 + 4 + keyName.Length];
            currentDigest.CopyTo(step1);
            BinaryPrimitives.WriteUInt32BigEndian(step1[32..36], CcPolicyAuthorize);
            keyName.CopyTo(step1[36..]);
            var intermediate = SHA256.HashData(step1);

            var step2 = new byte[32 + policyRef.Length];
            intermediate.CopyTo(step2, 0);
            policyRef.CopyTo(step2, 32);
            currentDigest = SHA256.HashData(step2);
        }

        return currentDigest;
    }

    /// <summary>
    /// Computes the UKI PCR 11 sub-policy digest and signs <c>aHash = SHA256(approvedPolicy || policyRef)</c>
    /// with the IntoChat offline ECDSA P-256 PCR signing key so <c>TPM2_VerifySignature</c> + <c>TPM2_PolicyAuthorize</c> succeed.
    /// </summary>
    public static (byte[] ApprovedSubPolicyDigest, byte[] SignatureDer) SignAuthorizedUkiPcrPolicy(
        ECDsa pcrSigningKey,
        ReadOnlySpan<int> ukiPcrIndices,
        IReadOnlyDictionary<int, byte[]> expectedUkiPcrValues,
        ReadOnlySpan<byte> policyRef = default)
    {
        ArgumentNullException.ThrowIfNull(pcrSigningKey);
        var subPolicy = ExtendPolicyPcrDigest(new byte[32], ukiPcrIndices, expectedUkiPcrValues);
        var aHashInput = new byte[subPolicy.Length + policyRef.Length];
        subPolicy.CopyTo(aHashInput, 0);
        policyRef.CopyTo(aHashInput.AsSpan(subPolicy.Length));

        // SignData hashes aHashInput with SHA-256, producing signature over aHash = SHA256(approvedPolicy || policyRef)
        var derSig = pcrSigningKey.SignData(aHashInput, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return (subPolicy, derSig);
    }

    public Tpm2SealedBlob CreateSealedSecret(TpmHandle parent, ReadOnlySpan<byte> secret, Tpm2PcrPolicy policy)
    {
        if (secret.IsEmpty || secret.Length > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(secret), "TPM 2.0 KEYEDHASH sealed secret must be between 1 and 128 bytes.");
        }

        ArgumentNullException.ThrowIfNull(policy);
        var authPolicy = ComputeExpectedPolicyDigest(policy);

        var writer = new TpmBufferWriter(1024);
        var sensitiveOffset = 0;
        var sensitiveLength = secret.Length;
        try
        {
            writer.WriteUInt32(parent.Value);
            WriteEmptyPasswordAuthArea(ref writer);

            // inSensitive (TPM2B_SENSITIVE_CREATE): userAuth = empty, data = secret
            writer.WriteUInt16((ushort)(2 + 2 + secret.Length));
            writer.WriteUInt16(0); // userAuth.size = 0
            writer.WriteUInt16((ushort)secret.Length);
            sensitiveOffset = writer.Position;
            writer.WriteBytes(secret);

            // inPublic (TPM2B_PUBLIC): KEYEDHASH sealed data object (fixedTPM | fixedParent | noDA)
            var pub = new TpmBufferWriter(128);
            pub.WriteUInt16(AlgKeyedHash);
            pub.WriteUInt16(AlgSha256);
            pub.WriteUInt32(ObjFixedTpm | ObjFixedParent | ObjNoDa);
            pub.WriteTPM2B(authPolicy);
            pub.WriteUInt16(AlgNull); // scheme = TPM_ALG_NULL (sealing data object)
            pub.WriteUInt16(0); // unique.size = 0
            writer.WriteTPM2B(pub.WrittenSpan);

            writer.WriteUInt16(0); // outsideInfo
            writer.WriteUInt32(0); // creationPCR

            var resp = ExecuteCommand(TagSessions, CcCreate, writer.WrittenSpan, "TPM2_Create");
            var reader = new TpmBufferReader(resp[10..]);
            _ = reader.ReadUInt32(); // parameterSize
            var outPrivate = reader.ReadTPM2B().ToArray();
            var outPublic = reader.ReadTPM2B().ToArray();
            return new Tpm2SealedBlob(outPrivate, outPublic);
        }
        finally
        {
            writer.ZeroSlice(sensitiveOffset, sensitiveLength);
        }
    }

    public byte[] UnsealSecret(TpmHandle parent, Tpm2SealedBlob blob, Tpm2PcrPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(policy);

        var itemHandle = LoadObject(parent, blob);
        try
        {
            var policySession = StartPolicySession(SePolicy);
            try
            {
                SatisfyPolicySession(policySession, policy);

                var writer = new TpmBufferWriter(256);
                writer.WriteUInt32(itemHandle.Value);
                WritePolicySessionAuthArea(ref writer, policySession, continueSession: false);

                byte[] respBuffer = new byte[1024];
                try
                {
                    var resp = ExecuteCommandInto(TagSessions, CcUnseal, writer.WrittenSpan, respBuffer, "TPM2_Unseal");
                    var reader = new TpmBufferReader(resp[10..]);
                    _ = reader.ReadUInt32(); // parameterSize
                    return reader.ReadTPM2B().ToArray();
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(respBuffer);
                }
            }
            catch
            {
                TryFlushQuietly(policySession);
                throw;
            }
        }
        finally
        {
            FlushContext(itemHandle);
        }
    }

    private TpmHandle LoadObject(TpmHandle parent, Tpm2SealedBlob blob)
    {
        var writer = new TpmBufferWriter(1024);
        writer.WriteUInt32(parent.Value);
        WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteTPM2B(blob.PrivateBlob);
        writer.WriteTPM2B(blob.PublicBlob);

        var resp = ExecuteCommand(TagSessions, CcLoad, writer.WrittenSpan, "TPM2_Load");
        var handle = BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]);
        return new TpmHandle(handle);
    }

    private TpmHandle StartPolicySession(byte sessionType)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(TpmHandle.RhNull.Value); // tpmKey = TPM_RH_NULL
        writer.WriteUInt32(TpmHandle.RhNull.Value); // bind = TPM_RH_NULL
        Span<byte> nonceCaller = stackalloc byte[32];
        RandomNumberGenerator.Fill(nonceCaller);
        writer.WriteTPM2B(nonceCaller);
        writer.WriteUInt16(0); // encryptedSalt = empty
        writer.WriteByte(sessionType);
        writer.WriteUInt16(AlgNull); // symmetric = TPM_ALG_NULL
        writer.WriteUInt16(AlgSha256); // authHash = SHA256

        var resp = ExecuteCommand(TagNoSessions, CcStartAuthSession, writer.WrittenSpan, "TPM2_StartAuthSession");
        var sessionHandle = BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]);
        return new TpmHandle(sessionHandle);
    }

    private void SatisfyPolicySession(TpmHandle policySession, Tpm2PcrPolicy policy)
    {
        if (policy.RawPcrIndices is { Length: > 0 } rawIndices)
        {
            ExecutePolicyPcr(policySession, rawIndices);
        }

        if (policy.AuthorizedSignerPublicKeySpki is { Length: > 0 } signerSpki)
        {
            if (policy.SignedUkiPcrIndices is not { Length: > 0 } ukiIndices
                || policy.SignedUkiPolicyDigestSignatureDer is not { Length: > 0 } sigDer)
            {
                throw new Tpm2CustodyException(
                    Tpm2DiagnosticCode.PolicyFail,
                    "Signed PCR 11 UKI authorization requires SignedUkiPcrIndices and SignedUkiPolicyDigestSignatureDer.");
            }

            // 1. Run a trial session (or live PCR read) over the live PCR 11 values to obtain the live approvedPolicy digest
            var liveUkiPcrs = ReadPcrsSha256(ukiIndices);
            var approvedPolicy = ExtendPolicyPcrDigest(new byte[32], ukiIndices, liveUkiPcrs);
            var policyRef = policy.PolicyRef ?? [];

            var aHashInput = new byte[approvedPolicy.Length + policyRef.Length];
            approvedPolicy.CopyTo(aHashInput, 0);
            policyRef.CopyTo(aHashInput.AsSpan(approvedPolicy.Length));
            var aHash = SHA256.HashData(aHashInput);

            // 2. Load the IntoChat offline PCR signing public key into TPM_RH_NULL hierarchy
            var (keyHandle, keyName) = LoadExternalEccP256PublicKey(signerSpki);
            byte[] ticketHierarchyAndDigest;
            try
            {
                ticketHierarchyAndDigest = VerifyEcdsaSignature(keyHandle, aHash, sigDer);
            }
            finally
            {
                FlushContext(keyHandle);
            }

            // 3. Authorize the policy session via TPM2_PolicyAuthorize
            var writer = new TpmBufferWriter(512);
            writer.WriteUInt32(policySession.Value);
            writer.WriteTPM2B(approvedPolicy);
            writer.WriteTPM2B(policyRef);
            writer.WriteTPM2B(keyName);
            writer.WriteBytes(ticketHierarchyAndDigest);

            _ = ExecuteCommand(TagNoSessions, CcPolicyAuthorize, writer.WrittenSpan, "TPM2_PolicyAuthorize");
        }
    }

    private void ExecutePolicyPcr(TpmHandle policySession, ReadOnlySpan<int> pcrIndices)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(policySession.Value);
        writer.WriteUInt16(0); // pcrDigest empty -> TPM computes digest directly from live chip PCR registers!
        WritePcrSelectionSha256(ref writer, pcrIndices);

        _ = ExecuteCommand(TagNoSessions, CcPolicyPcr, writer.WrittenSpan, "TPM2_PolicyPCR");
    }

    private (TpmHandle Handle, byte[] Name) LoadExternalEccP256PublicKey(ReadOnlySpan<byte> spki)
    {
        var pubPayload = BuildEccP256SignPublicArea(spki);

        var writer = new TpmBufferWriter(256);
        writer.WriteUInt16(0); // inPrivate empty (public key only)
        writer.WriteTPM2B(pubPayload);
        writer.WriteUInt32(TpmHandle.RhNull.Value); // hierarchy = TPM_RH_NULL

        var resp = ExecuteCommand(TagNoSessions, CcLoadExternal, writer.WrittenSpan, "TPM2_LoadExternal");
        var handle = BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]);
        var reader = new TpmBufferReader(resp[14..]);
        var name = reader.ReadTPM2B().ToArray();
        return (new TpmHandle(handle), name);
    }

    private byte[] VerifyEcdsaSignature(TpmHandle keyHandle, ReadOnlySpan<byte> digest32, ReadOnlySpan<byte> derSignature)
    {
        var (r, s) = ParseDerEcdsaSignatureP256(derSignature);

        var writer = new TpmBufferWriter(256);
        writer.WriteUInt32(keyHandle.Value);
        writer.WriteTPM2B(digest32);
        // TPMT_SIGNATURE: sigAlg = TPM_ALG_ECDSA, hash = TPM_ALG_SHA256, signatureR (TPM2B), signatureS (TPM2B)
        writer.WriteUInt16(AlgEcdsa);
        writer.WriteUInt16(AlgSha256);
        writer.WriteTPM2B(r);
        writer.WriteTPM2B(s);

        var resp = ExecuteCommand(TagNoSessions, CcVerifySignature, writer.WrittenSpan, "TPM2_VerifySignature");
        // Response payload at offset 10 is TPMT_TK_VERIFIED: tag (2B) | hierarchy (4B) | digest (TPM2B)
        return resp[10..].ToArray();
    }

    private static byte[] ComputeEccP256PublicNameFromSpki(ReadOnlySpan<byte> spki)
    {
        var pubArea = BuildEccP256SignPublicArea(spki);
        var hash = SHA256.HashData(pubArea);
        var name = new byte[2 + hash.Length];
        BinaryPrimitives.WriteUInt16BigEndian(name.AsSpan(0, 2), AlgSha256);
        hash.CopyTo(name.AsSpan(2));
        return name;
    }

    private static byte[] BuildEccP256SignPublicArea(ReadOnlySpan<byte> spki)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(spki, out _);
        var p = ecdsa.ExportParameters(includePrivateParameters: false);

        var pub = new TpmBufferWriter(160);
        pub.WriteUInt16(AlgEcc);
        pub.WriteUInt16(AlgSha256);
        pub.WriteUInt32(ObjSignEncrypt | ObjUserWithAuth);
        pub.WriteUInt16(0); // authPolicy empty
        pub.WriteUInt16(AlgNull); // symmetric = TPM_ALG_NULL
        pub.WriteUInt16(AlgEcdsa); // scheme = TPM_ALG_ECDSA
        pub.WriteUInt16(AlgSha256); // scheme hash = SHA256
        pub.WriteUInt16(EccNistP256);
        pub.WriteUInt16(AlgNull); // kdf
        pub.WriteTPM2B(p.Q.X!);
        pub.WriteTPM2B(p.Q.Y!);
        return pub.WrittenSpan.ToArray();
    }

    private static (byte[] R, byte[] S) ParseDerEcdsaSignatureP256(ReadOnlySpan<byte> der)
    {
        var reader = new System.Formats.Asn1.AsnReader(der.ToArray(), System.Formats.Asn1.AsnEncodingRules.DER);
        var seq = reader.ReadSequence();
        var rBig = seq.ReadIntegerBytes().Span;
        var sBig = seq.ReadIntegerBytes().Span;
        return (NormalizeFixed32(rBig), NormalizeFixed32(sBig));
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

        // 1. Concatenate selected PCR values in ascending PCR index order and SHA-256 hash them
        var concat = new byte[sorted.Length * 32];
        for (var i = 0; i < sorted.Length; i++)
        {
            if (!pcrValues.TryGetValue(sorted[i], out var val) || val.Length != 32)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Missing 32-byte SHA-256 value for PCR {sorted[i]}.");
            }

            val.CopyTo(concat.AsSpan(i * 32, 32));
        }

        var pcrCompositeHash = SHA256.HashData(concat);

        // 2. Serialize TPML_PCR_SELECTION exactly as sent in TPM2_PolicyPCR
        var selWriter = new TpmBufferWriter(32);
        WritePcrSelectionSha256(ref selWriter, sorted);
        var selBytes = selWriter.WrittenSpan;

        // 3. policyDigest' = SHA256(policyDigest || TPM_CC_PolicyPCR || TPML_PCR_SELECTION || pcrCompositeHash)
        var step = new byte[32 + 4 + selBytes.Length + 32];
        currentDigest32.CopyTo(step.AsSpan(0, 32));
        BinaryPrimitives.WriteUInt32BigEndian(step.AsSpan(32, 4), CcPolicyPcr);
        selBytes.CopyTo(step.AsSpan(36, selBytes.Length));
        pcrCompositeHash.CopyTo(step.AsSpan(36 + selBytes.Length, 32));
        return SHA256.HashData(step);
    }

    private static void WritePcrSelectionSha256(ref TpmBufferWriter writer, ReadOnlySpan<int> pcrIndices)
    {
        Span<byte> bitmap = stackalloc byte[3];
        bitmap.Clear();
        foreach (var idx in pcrIndices)
        {
            if (idx is < 0 or > 23)
            {
                throw new ArgumentOutOfRangeException(nameof(pcrIndices), $"PCR index {idx} is outside 0..23.");
            }

            bitmap[idx / 8] |= (byte)(1 << (idx % 8));
        }

        writer.WriteUInt32(1); // TPML_PCR_SELECTION.count = 1
        writer.WriteUInt16(AlgSha256);
        writer.WriteByte(3); // sizeofSelect = 3 (PCRs 0..23)
        writer.WriteBytes(bitmap);
    }

    internal static void WriteEmptyPasswordAuthArea(ref TpmBufferWriter writer)
    {
        // authSize = 9: sessionHandle (4B = TPM_RS_PW) + nonce (2B = 0) + sessionAttributes (1B = 1 continueSession) + hmac (2B = 0)
        writer.WriteUInt32(9);
        writer.WriteUInt32(TpmHandle.RsPw.Value);
        writer.WriteUInt16(0);
        writer.WriteByte(0x01);
        writer.WriteUInt16(0);
    }

    internal static void WritePolicySessionAuthArea(ref TpmBufferWriter writer, TpmHandle session, bool continueSession)
    {
        writer.WriteUInt32(9);
        writer.WriteUInt32(session.Value);
        writer.WriteUInt16(0);
        writer.WriteByte(continueSession ? (byte)0x01 : (byte)0x00);
        writer.WriteUInt16(0);
    }

    internal ReadOnlySpan<byte> ExecuteCommand(ushort tag, uint commandCode, ReadOnlySpan<byte> body, string commandName)
    {
        var respBuffer = new byte[2048];
        return ExecuteCommandInto(tag, commandCode, body, respBuffer, commandName);
    }

    internal ReadOnlySpan<byte> ExecuteCommandInto(ushort tag, uint commandCode, ReadOnlySpan<byte> body, Span<byte> respBuffer, string commandName)
    {
        var totalSize = 10 + body.Length;
        var cmdBuffer = new byte[totalSize];
        try
        {
            WriteHeader(cmdBuffer, tag, (uint)totalSize, commandCode);
            body.CopyTo(cmdBuffer.AsSpan(10));

            var reply = _transport.Transmit(cmdBuffer, respBuffer);
            var rc = ReadResponseCode(reply);
            if (rc != 0)
            {
                throw Tpm2CustodyException.FromResponseCode(rc, commandName);
            }

            return reply;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(cmdBuffer);
        }
    }

    private Tpm2DiagnosticCode? _lastFlushDiagnostic;

    public Tpm2DiagnosticCode? LastFlushDiagnostic => _lastFlushDiagnostic;

    private void TryFlushQuietly(TpmHandle handle)
    {
        try { FlushContext(handle); }
        catch (Tpm2CustodyException ex) { _lastFlushDiagnostic = ex.Code; }
    }

    internal static void WriteHeader(Span<byte> buffer, ushort tag, uint size, uint commandCode)
    {
        BinaryPrimitives.WriteUInt16BigEndian(buffer[0..2], tag);
        BinaryPrimitives.WriteUInt32BigEndian(buffer[2..6], size);
        BinaryPrimitives.WriteUInt32BigEndian(buffer[6..10], commandCode);
    }

    internal static uint ReadResponseCode(ReadOnlySpan<byte> response)
    {
        if (response.Length < 10)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Truncated TPM 2.0 response header.");
        }

        return BinaryPrimitives.ReadUInt32BigEndian(response[6..10]);
    }
}

internal struct TpmBufferWriter(int initialCapacity)
{
    private readonly byte[] _buffer = new byte[initialCapacity];
    private int _position = 0;

    public readonly int Position => _position;

    public readonly ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _position);

    public void WriteByte(byte value)
    {
        _buffer[_position++] = value;
    }

    public void WriteUInt16(ushort value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(_buffer.AsSpan(_position, 2), value);
        _position += 2;
    }

    public void WriteUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(_buffer.AsSpan(_position, 4), value);
        _position += 4;
    }

    public void WriteUInt64(ulong value)
    {
        BinaryPrimitives.WriteUInt64BigEndian(_buffer.AsSpan(_position, 8), value);
        _position += 8;
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        bytes.CopyTo(_buffer.AsSpan(_position, bytes.Length));
        _position += bytes.Length;
    }

    public void WriteTPM2B(ReadOnlySpan<byte> payload)
    {
        WriteUInt16((ushort)payload.Length);
        WriteBytes(payload);
    }

    public readonly void ZeroSlice(int offset, int length)
    {
        if (length > 0 && offset >= 0 && offset + length <= _buffer.Length)
        {
            CryptographicOperations.ZeroMemory(_buffer.AsSpan(offset, length));
        }
    }
}

internal ref struct TpmBufferReader(ReadOnlySpan<byte> span)
{
    private readonly ReadOnlySpan<byte> _span = span;
    private int _position = 0;

    public byte ReadByte()
    {
        if (_position + 1 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        return _span[_position++];
    }

    public ushort ReadUInt16()
    {
        if (_position + 2 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var v = BinaryPrimitives.ReadUInt16BigEndian(_span.Slice(_position, 2));
        _position += 2;
        return v;
    }

    public uint ReadUInt32()
    {
        if (_position + 4 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var v = BinaryPrimitives.ReadUInt32BigEndian(_span.Slice(_position, 4));
        _position += 4;
        return v;
    }

    public ulong ReadUInt64()
    {
        if (_position + 8 > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var v = BinaryPrimitives.ReadUInt64BigEndian(_span.Slice(_position, 8));
        _position += 8;
        return v;
    }

    public ReadOnlySpan<byte> ReadBytes(int length)
    {
        if (length < 0 || _position + length > _span.Length)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, "Unexpected end of TPM 2.0 response buffer.");
        }

        var s = _span.Slice(_position, length);
        _position += length;
        return s;
    }

    public ReadOnlySpan<byte> ReadTPM2B()
    {
        var len = ReadUInt16();
        return ReadBytes(len);
    }
}
