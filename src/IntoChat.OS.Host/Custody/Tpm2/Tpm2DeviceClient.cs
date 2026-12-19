using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

public sealed partial class Tpm2DeviceClient(ITpm2Transport transport)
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

    public const uint ObjFixedTpm = 1u << 1;
    public const uint ObjFixedParent = 1u << 4;
    public const uint ObjSensitiveDataOrigin = 1u << 5;
    public const uint ObjUserWithAuth = 1u << 6;
    public const uint ObjNoDa = 1u << 10;
    public const uint ObjRestricted = 1u << 16;
    public const uint ObjDecrypt = 1u << 17;
    public const uint ObjSignEncrypt = 1u << 18;

    private readonly ITpm2Transport _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private Tpm2DiagnosticCode? _lastFlushDiagnostic;

    public Tpm2DiagnosticCode? LastFlushDiagnostic => _lastFlushDiagnostic;

    public void StartupClear()
    {
        Span<byte> cmd = stackalloc byte[12];
        Tpm2WireProtocol.WriteHeader(cmd, TagNoSessions, 12, CcStartup);
        BinaryPrimitives.WriteUInt16BigEndian(cmd[10..12], 0x0000);

        Span<byte> resp = stackalloc byte[64];
        var rc = Tpm2WireProtocol.ReadResponseCode(_transport.Transmit(cmd, resp));
        if (rc != 0 && rc != 0x00000100)
        {
            throw Tpm2CustodyException.FromResponseCode(rc, "TPM2_Startup");
        }
    }

    public TpmHandle CreatePrimaryStorageKeyP256()
    {
        var writer = new TpmBufferWriter(512);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt16(4);
        writer.WriteUInt16(0);
        writer.WriteUInt16(0);
        writer.WriteTPM2B(BuildPrimaryStoragePublicP256());
        writer.WriteUInt16(0);
        writer.WriteUInt32(0);

        var resp = ExecuteCommand(TagSessions, CcCreatePrimary, writer.WrittenSpan, "TPM2_CreatePrimary");
        return new TpmHandle(BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]));
    }

    public void FlushContext(TpmHandle handle)
    {
        var writer = new TpmBufferWriter(16);
        writer.WriteUInt32(handle.Value);
        _ = ExecuteCommand(TagNoSessions, CcFlushContext, writer.WrittenSpan, "TPM2_FlushContext");
    }

    public byte[] ComputeExpectedPolicyDigest(Tpm2PcrPolicy policy, IReadOnlyDictionary<int, byte[]>? rawPcrValuesOverride = null)
        => Tpm2PolicyEngine.ComputeExpectedPolicyDigest(this, policy, rawPcrValuesOverride);

    public static (byte[] ApprovedSubPolicyDigest, byte[] SignatureDer) SignAuthorizedUkiPcrPolicy(
        ECDsa pcrSigningKey,
        ReadOnlySpan<int> ukiPcrIndices,
        IReadOnlyDictionary<int, byte[]> expectedUkiPcrValues,
        ReadOnlySpan<byte> policyRef = default)
        => Tpm2PolicyEngine.SignAuthorizedUkiPcrPolicy(pcrSigningKey, ukiPcrIndices, expectedUkiPcrValues, policyRef);

    public Tpm2SealedBlob CreateSealedSecret(TpmHandle parent, ReadOnlySpan<byte> secret, Tpm2PcrPolicy policy)
    {
        if (secret.IsEmpty || secret.Length > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(secret), "TPM 2.0 KEYEDHASH sealed secret must be between 1 and 128 bytes.");
        }

        ArgumentNullException.ThrowIfNull(policy);
        return CreateSealedSecretWithPolicy(parent, secret, ComputeExpectedPolicyDigest(policy));
    }

    private Tpm2SealedBlob CreateSealedSecretWithPolicy(TpmHandle parent, ReadOnlySpan<byte> secret, byte[] authPolicy)
    {
        var writer = new TpmBufferWriter(1024);
        var sensitiveOffset = 0;
        try
        {
            writer.WriteUInt32(parent.Value);
            Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
            writer.WriteUInt16((ushort)(4 + secret.Length));
            writer.WriteUInt16(0);
            writer.WriteUInt16((ushort)secret.Length);
            sensitiveOffset = writer.Position;
            writer.WriteBytes(secret);
            writer.WriteTPM2B(BuildKeyedHashPublic(authPolicy));
            writer.WriteUInt16(0);
            writer.WriteUInt32(0);

            var resp = ExecuteCommand(TagSessions, CcCreate, writer.WrittenSpan, "TPM2_Create");
            var reader = new TpmBufferReader(resp[10..]);
            _ = reader.ReadUInt32();
            return new Tpm2SealedBlob(reader.ReadTPM2B().ToArray(), reader.ReadTPM2B().ToArray());
        }
        finally { writer.ZeroSlice(sensitiveOffset, secret.Length); }
    }

    public byte[] UnsealSecret(TpmHandle parent, Tpm2SealedBlob blob, Tpm2PcrPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(blob);
        ArgumentNullException.ThrowIfNull(policy);
        var itemHandle = LoadObject(parent, blob);
        try { return UnsealLoadedObject(itemHandle, policy); }
        finally { FlushContext(itemHandle); }
    }

    private byte[] UnsealLoadedObject(TpmHandle itemHandle, Tpm2PcrPolicy policy)
    {
        var policySession = StartPolicySession(SePolicy);
        try
        {
            Tpm2PolicyEngine.SatisfyPolicySession(this, policySession, policy);
            var writer = new TpmBufferWriter(256);
            writer.WriteUInt32(itemHandle.Value);
            Tpm2WireProtocol.WritePolicySessionAuthArea(ref writer, policySession, continueSession: false);
            var respBuffer = new byte[1024];
            try
            {
                var resp = ExecuteCommandInto(TagSessions, CcUnseal, writer.WrittenSpan, respBuffer, "TPM2_Unseal");
                var reader = new TpmBufferReader(resp[10..]);
                _ = reader.ReadUInt32();
                return reader.ReadTPM2B().ToArray();
            }
            finally { CryptographicOperations.ZeroMemory(respBuffer); }
        }
        catch { TryFlushQuietly(policySession); throw; }
    }
}
