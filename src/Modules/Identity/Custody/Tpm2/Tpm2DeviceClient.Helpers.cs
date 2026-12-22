using System.Buffers.Binary;
using System.Security.Cryptography;

namespace IntoChat.OS.Host.Custody.Tpm2;

public sealed partial class Tpm2DeviceClient
{
    public IReadOnlyDictionary<int, byte[]> ReadPcrsSha256(ReadOnlySpan<int> pcrIndices)
    {
        var result = new Dictionary<int, byte[]>(pcrIndices.Length);
        if (pcrIndices.IsEmpty)
        {
            return result;
        }

        var sorted = pcrIndices.ToArray();
        Array.Sort(sorted);
        for (var offset = 0; offset < sorted.Length; offset += 8)
        {
            ReadPcrBatch(sorted.AsSpan(offset, Math.Min(8, sorted.Length - offset)), result);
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
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt32(1);
        writer.WriteUInt16(AlgSha256);
        writer.WriteBytes(sha256Digest);
        _ = ExecuteCommand(TagSessions, CcPcrExtend, writer.WrittenSpan, "TPM2_PCR_Extend");
    }

    private void ReadPcrBatch(ReadOnlySpan<int> batch, Dictionary<int, byte[]> result)
    {
        var writer = new TpmBufferWriter(64);
        Tpm2WireProtocol.WritePcrSelectionSha256(ref writer, batch);
        var resp = ExecuteCommand(TagNoSessions, CcPcrRead, writer.WrittenSpan, "TPM2_PCR_Read");
        var reader = new TpmBufferReader(resp[10..]);
        _ = reader.ReadUInt32();
        var selCount = reader.ReadUInt32();
        for (var s = 0; s < selCount; s++)
        {
            _ = reader.ReadUInt16();
            _ = reader.ReadBytes(reader.ReadByte());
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

    private static ReadOnlySpan<byte> BuildPrimaryStoragePublicP256()
    {
        var pub = new TpmBufferWriter(128);
        pub.WriteUInt16(AlgEcc);
        pub.WriteUInt16(AlgSha256);
        pub.WriteUInt32(ObjFixedTpm | ObjFixedParent | ObjSensitiveDataOrigin | ObjUserWithAuth | ObjRestricted | ObjDecrypt);
        pub.WriteUInt16(0);
        pub.WriteUInt16(AlgAes);
        pub.WriteUInt16(128);
        pub.WriteUInt16(AlgCfb);
        pub.WriteUInt16(AlgNull);
        pub.WriteUInt16(EccNistP256);
        pub.WriteUInt16(AlgNull);
        pub.WriteUInt16(0);
        pub.WriteUInt16(0);
        return pub.WrittenSpan;
    }

    private static ReadOnlySpan<byte> BuildKeyedHashPublic(ReadOnlySpan<byte> authPolicy)
    {
        var pub = new TpmBufferWriter(128);
        pub.WriteUInt16(AlgKeyedHash);
        pub.WriteUInt16(AlgSha256);
        pub.WriteUInt32(ObjFixedTpm | ObjFixedParent | ObjNoDa);
        pub.WriteTPM2B(authPolicy);
        pub.WriteUInt16(AlgNull);
        pub.WriteUInt16(0);
        return pub.WrittenSpan;
    }

    private TpmHandle LoadObject(TpmHandle parent, Tpm2SealedBlob blob)
    {
        var writer = new TpmBufferWriter(1024);
        writer.WriteUInt32(parent.Value);
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteTPM2B(blob.PrivateBlob);
        writer.WriteTPM2B(blob.PublicBlob);
        var resp = ExecuteCommand(TagSessions, CcLoad, writer.WrittenSpan, "TPM2_Load");
        return new TpmHandle(BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]));
    }

    private TpmHandle StartPolicySession(byte sessionType)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(TpmHandle.RhNull.Value);
        writer.WriteUInt32(TpmHandle.RhNull.Value);
        Span<byte> nonceCaller = stackalloc byte[32];
        RandomNumberGenerator.Fill(nonceCaller);
        writer.WriteTPM2B(nonceCaller);
        writer.WriteUInt16(0);
        writer.WriteByte(sessionType);
        writer.WriteUInt16(AlgNull);
        writer.WriteUInt16(AlgSha256);
        var resp = ExecuteCommand(TagNoSessions, CcStartAuthSession, writer.WrittenSpan, "TPM2_StartAuthSession");
        return new TpmHandle(BinaryPrimitives.ReadUInt32BigEndian(resp[10..14]));
    }

    internal ReadOnlySpan<byte> ExecuteCommand(ushort tag, uint commandCode, ReadOnlySpan<byte> body, string commandName)
        => ExecuteCommandInto(tag, commandCode, body, new byte[2048], commandName);

    internal ReadOnlySpan<byte> ExecuteCommandInto(ushort tag, uint commandCode, ReadOnlySpan<byte> body, Span<byte> respBuffer, string commandName)
    {
        var totalSize = 10 + body.Length;
        var cmdBuffer = new byte[totalSize];
        try
        {
            Tpm2WireProtocol.WriteHeader(cmdBuffer, tag, (uint)totalSize, commandCode);
            body.CopyTo(cmdBuffer.AsSpan(10));
            var reply = _transport.Transmit(cmdBuffer, respBuffer);
            var rc = Tpm2WireProtocol.ReadResponseCode(reply);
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

    private void TryFlushQuietly(TpmHandle handle)
    {
        try { FlushContext(handle); }
        catch (Tpm2CustodyException ex) { _lastFlushDiagnostic = ex.Code; }
    }
}
