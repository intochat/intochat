using System.Buffers.Binary;

namespace IntoChat.OS.Host.Custody.Tpm2;

/// <summary>
/// Hardware monotonic anti-rollback counter port backed by TPM 2.0 Owner-hierarchy NVRAM
/// (<c>TPM2_NV_DefineSpace</c> with <c>TPM_NT_COUNTER</c>, <c>TPM2_NV_Increment</c>, <c>TPM2_NV_Read</c>, <c>TPM2_NV_ReadPublic</c>).
/// Mathematically guarantees that an attacker with raw NVMe disk write access cannot decrement the OS security epoch.
/// </summary>
public sealed class Tpm2NvCounterClient(ITpm2Transport transport)
{
    public const uint OsSecurityEpochNvIndex = 0x01500049;

    private const uint CcNvDefineSpace = 0x0000012A;
    private const uint CcNvIncrement = 0x00000134;
    private const uint CcNvRead = 0x0000014E;
    private const uint CcNvReadPublic = 0x00000169;

    // TPMA_NV attributes:
    // Bits 7..4 = TPM_NT_COUNTER (1 << 4 = 0x10)
    // OWNERWRITE (1 << 1), OWNERREAD (1 << 17), AUTHREAD (1 << 18), AUTHWRITE (1 << 2), NO_DA (1 << 27), WRITTEN (1 << 29)
    private const uint TpmaNvCounterOwnerReadWrite = (1u << 4) | (1u << 1) | (1u << 17) | (1u << 27);

    private readonly Tpm2DeviceClient _client = new(transport ?? throw new ArgumentNullException(nameof(transport)));

    public ulong ReadOrInitializeMonotonicEpoch(uint nvIndex = OsSecurityEpochNvIndex)
    {
        if (!TryReadCounter(nvIndex, out var current))
        {
            DefineCounterSpace(nvIndex);
            IncrementOnce(nvIndex);
            if (!TryReadCounter(nvIndex, out current))
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.NvNotInitialized, $"Failed to read newly initialized TPM 2.0 NV monotonic counter 0x{nvIndex:X8}.");
            }
        }

        return current;
    }

    public ulong IncrementToAtLeast(ulong targetEpoch, uint nvIndex = OsSecurityEpochNvIndex)
    {
        var current = ReadOrInitializeMonotonicEpoch(nvIndex);
        if (targetEpoch < current)
        {
            throw new Tpm2CustodyException(
                Tpm2DiagnosticCode.NvCounterRollbackRefused,
                $"Refusing security epoch rollback: target epoch {targetEpoch} is lower than TPM 2.0 hardware monotonic counter {current}.");
        }

        if (targetEpoch == current)
        {
            return current;
        }

        var delta = targetEpoch - current;
        if (delta > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(targetEpoch), $"Target epoch jump ({delta}) exceeds single-update safety bound (1024).");
        }

        for (ulong i = 0; i < delta; i++)
        {
            IncrementOnce(nvIndex);
        }

        if (!TryReadCounter(nvIndex, out var updated) || updated < targetEpoch)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"TPM 2.0 NV counter 0x{nvIndex:X8} failed to reach target epoch {targetEpoch}.");
        }

        return updated;
    }

    private bool TryReadCounter(uint nvIndex, out ulong value)
    {
        value = 0;
        var pubWriter = new TpmBufferWriter(32);
        pubWriter.WriteUInt32(nvIndex);
        try
        {
            _ = _client.ExecuteCommand(Tpm2DeviceClient.TagNoSessions, CcNvReadPublic, pubWriter.WrittenSpan, "TPM2_NV_ReadPublic");
        }
        catch (Tpm2CustodyException ex) when (ex.Code == Tpm2DiagnosticCode.NvNotInitialized)
        {
            return false;
        }

        var readWriter = new TpmBufferWriter(64);
        readWriter.WriteUInt32(TpmHandle.RhOwner.Value); // authHandle = TPM_RH_OWNER
        readWriter.WriteUInt32(nvIndex); // nvIndex
        Tpm2DeviceClient.WriteEmptyPasswordAuthArea(ref readWriter);
        readWriter.WriteUInt16(8); // size = 8 bytes (64-bit monotonic counter)
        readWriter.WriteUInt16(0); // offset = 0

        try
        {
            var resp = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvRead, readWriter.WrittenSpan, "TPM2_NV_Read");
            var reader = new TpmBufferReader(resp[10..]);
            _ = reader.ReadUInt32(); // parameterSize
            var data = reader.ReadTPM2B();
            if (data.Length != 8)
            {
                throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Expected 8-byte TPM_NT_COUNTER value, got {data.Length} bytes.");
            }

            value = BinaryPrimitives.ReadUInt64BigEndian(data);
            return true;
        }
        catch (Tpm2CustodyException ex) when (ex.TpmResponseCode == 0x0000014B) // TPM_RC_NV_UNINITIALIZED (defined but not incremented yet)
        {
            IncrementOnce(nvIndex);
            var resp = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvRead, readWriter.WrittenSpan, "TPM2_NV_Read");
            var reader = new TpmBufferReader(resp[10..]);
            _ = reader.ReadUInt32();
            value = BinaryPrimitives.ReadUInt64BigEndian(reader.ReadTPM2B());
            return true;
        }
    }

    private void DefineCounterSpace(uint nvIndex)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        Tpm2DeviceClient.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt16(0); // auth = empty

        // TPMS_NV_PUBLIC
        var pub = new TpmBufferWriter(32);
        pub.WriteUInt32(nvIndex);
        pub.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        pub.WriteUInt32(TpmaNvCounterOwnerReadWrite);
        pub.WriteUInt16(0); // authPolicy = empty
        pub.WriteUInt16(8); // dataSize = 8 bytes
        writer.WriteTPM2B(pub.WrittenSpan);

        _ = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvDefineSpace, writer.WrittenSpan, "TPM2_NV_DefineSpace");
    }

    private void IncrementOnce(uint nvIndex)
    {
        var writer = new TpmBufferWriter(64);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        writer.WriteUInt32(nvIndex);
        Tpm2DeviceClient.WriteEmptyPasswordAuthArea(ref writer);

        _ = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvIncrement, writer.WrittenSpan, "TPM2_NV_Increment");
    }
}
