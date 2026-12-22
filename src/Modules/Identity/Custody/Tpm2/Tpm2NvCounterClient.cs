using System.Buffers.Binary;

namespace IntoChat.OS.Host.Custody.Tpm2;

public sealed class Tpm2NvCounterClient(ITpm2Transport transport)
{
    public const uint OsSecurityEpochNvIndex = 0x01500049;

    private const uint CcNvDefineSpace = 0x0000012A;
    private const uint CcNvIncrement = 0x00000134;
    private const uint CcNvRead = 0x0000014E;
    private const uint CcNvReadPublic = 0x00000169;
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

        if (targetEpoch == current) { return current; }
        var delta = targetEpoch - current;
        if (delta > 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(targetEpoch), $"Target epoch jump ({delta}) exceeds single-update safety bound (1024).");
        }

        for (ulong i = 0; i < delta; i++) { IncrementOnce(nvIndex); }
        return !TryReadCounter(nvIndex, out var updated) || updated < targetEpoch
            ? throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"TPM 2.0 NV counter 0x{nvIndex:X8} failed to reach target epoch {targetEpoch}.")
            : updated;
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

        var readWriter = BuildReadCommand(nvIndex);
        try
        {
            value = ReadCounterPayload(readWriter);
            return true;
        }
        catch (Tpm2CustodyException ex) when (ex.TpmResponseCode == 0x0000014B)
        {
            IncrementOnce(nvIndex);
            value = ReadCounterPayload(readWriter);
            return true;
        }
    }

    private static TpmBufferWriter BuildReadCommand(uint nvIndex)
    {
        var writer = new TpmBufferWriter(64);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        writer.WriteUInt32(nvIndex);
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt16(8);
        writer.WriteUInt16(0);
        return writer;
    }

    private ulong ReadCounterPayload(TpmBufferWriter readWriter)
    {
        var resp = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvRead, readWriter.WrittenSpan, "TPM2_NV_Read");
        var reader = new TpmBufferReader(resp[10..]);
        _ = reader.ReadUInt32();
        var data = reader.ReadTPM2B();
        if (data.Length != 8)
        {
            throw new Tpm2CustodyException(Tpm2DiagnosticCode.ProtocolError, $"Expected 8-byte TPM_NT_COUNTER value, got {data.Length} bytes.");
        }

        return BinaryPrimitives.ReadUInt64BigEndian(data);
    }

    private void DefineCounterSpace(uint nvIndex)
    {
        var writer = new TpmBufferWriter(128);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        writer.WriteUInt16(0);

        var pub = new TpmBufferWriter(32);
        pub.WriteUInt32(nvIndex);
        pub.WriteUInt16(Tpm2DeviceClient.AlgSha256);
        pub.WriteUInt32(TpmaNvCounterOwnerReadWrite);
        pub.WriteUInt16(0);
        pub.WriteUInt16(8);
        writer.WriteTPM2B(pub.WrittenSpan);

        _ = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvDefineSpace, writer.WrittenSpan, "TPM2_NV_DefineSpace");
    }

    private void IncrementOnce(uint nvIndex)
    {
        var writer = new TpmBufferWriter(64);
        writer.WriteUInt32(TpmHandle.RhOwner.Value);
        writer.WriteUInt32(nvIndex);
        Tpm2WireProtocol.WriteEmptyPasswordAuthArea(ref writer);
        _ = _client.ExecuteCommand(Tpm2DeviceClient.TagSessions, CcNvIncrement, writer.WrittenSpan, "TPM2_NV_Increment");
    }
}
