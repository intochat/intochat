using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using IntoChat.OS.Contracts.Decisions;
using IntoChat.OS.Modules.AI.Decisions;

namespace IntoChat.OS.Modules.Apps;

internal static class SkillWeightSerializer
{
    private const uint Magic = 0x48574349;
    private const byte FormatVersionLegacy = 1;
    private const byte FormatVersion = 2;
    private const byte PrecisionFp32 = 0;
    private const byte PrecisionFp16 = 1;
    private const int HeaderBytes = 16;
    private const int MetadataDigestBytes = 32;

    public static byte[] ComputeMetadataDigest(CompiledHeadBlobRef headRef)
    {
        ArgumentNullException.ThrowIfNull(headRef);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"icwh-meta-v2|{headRef.HeadId}|{headRef.Domain}|{headRef.HeadKind}|{headRef.VectorTagProfile}|{headRef.ReaderRevision}|{headRef.Representation}|{headRef.Dimensions}|{headRef.Temperature:R}|{headRef.AbstentionThreshold:R}");
        foreach (var action in headRef.Actions ?? []) { sb.Append('|').Append(action); }
        return SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    public static (CompiledHeadBlobRef HeadRef, SkillWeightBlob Blob, byte[] RawBytes) Serialize(
        CompiledDecisionHead head,
        bool useFloat16 = false)
    {
        ArgumentNullException.ThrowIfNull(head);
        var weights = head.Weights ?? [];
        var biases = head.Biases ?? [];
        var elemBytes = useFloat16 ? 2 : 4;
        var headRefUnsigned = CreateUnsignedRef(head);
        var metaDigest = ComputeMetadataDigest(headRefUnsigned);
        var buffer = new byte[HeaderBytes + ((weights.Length + biases.Length) * elemBytes) + MetadataDigestBytes];
        var span = buffer.AsSpan();
        WriteHeader(span, useFloat16, weights.Length, biases.Length);
        var offset = HeaderBytes;
        offset = WriteFloats(span, offset, weights, useFloat16);
        offset = WriteFloats(span, offset, biases, useFloat16);
        metaDigest.CopyTo(span.Slice(offset, MetadataDigestBytes));
        var casSha = CanonicalSha256.Hex(buffer);
        var blob = new SkillWeightBlob(casSha, Convert.ToBase64String(buffer));
        return (headRefUnsigned with { WeightsCasSha256 = casSha, WeightsByteLength = buffer.LongLength }, blob, buffer);
    }

    public static (CompiledHeadBlobRef HeadRef, SkillWeightBlob Blob, byte[] RawBytes) SerializeDto(
        CompiledDecisionHeadDto dto,
        bool useFloat16 = false)
        => Serialize(FromDto(dto), useFloat16);

    public static CompiledDecisionHead Deserialize(CompiledHeadBlobRef headRef, SkillWeightBlob blob)
    {
        ArgumentNullException.ThrowIfNull(headRef);
        ArgumentNullException.ThrowIfNull(blob);
        var raw = Convert.FromBase64String(blob.BlobBase64 ?? string.Empty);
        ValidateHeaderAndDigest(headRef, blob, raw, out var version, out var precision, out var weightCount, out var biasCount);
        var weights = new float[weightCount];
        var biases = new float[biasCount];
        var offset = HeaderBytes;
        offset = ReadFloats(raw.AsSpan(), offset, weights, precision == PrecisionFp16);
        _ = ReadFloats(raw.AsSpan(), offset, biases, precision == PrecisionFp16);
        return BuildHead(headRef, weights, biases);
    }

    public static CompiledDecisionHeadDto ToDto(CompiledDecisionHead head) => new(
        head.HeadId, head.Domain, head.Kind.ToString(), head.Tag.Encoder, head.Tag.ReaderRevision,
        head.Tag.Representation, head.Tag.Dimensions, head.Actions, head.Weights, head.Biases,
        head.Temperature, head.AbstentionThreshold, head.ReportEce, head.IsCalibrated, head.WeightsSha256);

    public static CompiledDecisionHead FromDto(CompiledDecisionHeadDto dto)
    {
        var kind = Enum.TryParse<HeadKind>(dto.HeadKind, ignoreCase: true, out var parsed) ? parsed : HeadKind.CosineAbstention;
        var tag = new VectorTag(dto.VectorTagProfile, Math.Max(1, dto.ReaderRevision), dto.Representation, Math.Max(1, dto.Dimensions), ["context"]);
        return new CompiledDecisionHead(dto.HeadId, dto.Domain, kind, tag, dto.Actions ?? [], dto.Weights ?? [],
            dto.Biases ?? [], dto.Temperature, dto.AbstentionThreshold, dto.ReportEce, dto.IsCalibrated, dto.WeightsSha256);
    }

    private static CompiledHeadBlobRef CreateUnsignedRef(CompiledDecisionHead head)
        => new(head.HeadId, head.Domain, head.Kind.ToString(), head.Tag.Encoder, head.Tag.ReaderRevision,
            head.Tag.Representation, head.Tag.Dimensions, head.Actions ?? [], head.Temperature, head.AbstentionThreshold,
            head.ReportEce, head.IsCalibrated, string.Empty, 0L);

    private static void WriteHeader(Span<byte> span, bool useFloat16, int weightCount, int biasCount)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(span[0..4], Magic);
        span[4] = FormatVersion;
        span[5] = useFloat16 ? PrecisionFp16 : PrecisionFp32;
        span[6] = 0;
        span[7] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(span[8..12], weightCount);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..16], biasCount);
    }

    private static int WriteFloats(Span<byte> dst, int offset, ReadOnlySpan<float> values, bool useFloat16)
    {
        if (useFloat16)
        {
            for (var i = 0; i < values.Length; i++)
            {
                BinaryPrimitives.WriteHalfLittleEndian(dst.Slice(offset, 2), (Half)values[i]);
                offset += 2;
            }
            return offset;
        }
        var byteCount = values.Length * 4;
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.AsBytes(values).CopyTo(dst.Slice(offset, byteCount));
            return offset + byteCount;
        }
        for (var i = 0; i < values.Length; i++) { BinaryPrimitives.WriteSingleLittleEndian(dst.Slice(offset, 4), values[i]); offset += 4; }
        return offset;
    }

    private static int ReadFloats(ReadOnlySpan<byte> src, int offset, Span<float> values, bool isFp16)
    {
        if (isFp16)
        {
            for (var i = 0; i < values.Length; i++)
            {
                values[i] = (float)BinaryPrimitives.ReadHalfLittleEndian(src.Slice(offset, 2));
                offset += 2;
            }
            return offset;
        }
        var byteCount = values.Length * 4;
        if (BitConverter.IsLittleEndian)
        {
            MemoryMarshal.Cast<byte, float>(src.Slice(offset, byteCount)).CopyTo(values);
            return offset + byteCount;
        }
        for (var i = 0; i < values.Length; i++) { values[i] = BinaryPrimitives.ReadSingleLittleEndian(src.Slice(offset, 4)); offset += 4; }
        return offset;
    }

    private static void ValidateHeaderAndDigest(
        CompiledHeadBlobRef headRef, SkillWeightBlob blob, byte[] raw,
        out byte version, out byte precision, out int weightCount, out int biasCount)
    {
        var actualSha = CanonicalSha256.Hex(raw);
        if (!string.Equals(actualSha, blob.CasSha256, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(actualSha, headRef.WeightsCasSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Weight blob SHA-256 mismatch for head '{headRef.HeadId}'.");
        }
        if (raw.Length != headRef.WeightsByteLength || raw.Length < HeaderBytes)
        {
            throw new InvalidDataException($"Weight blob byte length mismatch for head '{headRef.HeadId}'.");
        }
        var span = raw.AsSpan();
        version = span[4];
        if (BinaryPrimitives.ReadUInt32LittleEndian(span[0..4]) != Magic || (version != FormatVersion && version != FormatVersionLegacy))
        {
            throw new InvalidDataException($"Unsupported weight blob format for head '{headRef.HeadId}'.");
        }
        precision = span[5];
        weightCount = BinaryPrimitives.ReadInt32LittleEndian(span[8..12]);
        biasCount = BinaryPrimitives.ReadInt32LittleEndian(span[12..16]);
        ValidatePayloadSize(headRef, span, version, precision, weightCount, biasCount);
    }

    private static void ValidatePayloadSize(CompiledHeadBlobRef headRef, ReadOnlySpan<byte> span, byte version, byte precision, int weightCount, int biasCount)
    {
        if (weightCount < 0 || biasCount < 0)
        {
            throw new InvalidDataException($"Negative weight or bias count in head '{headRef.HeadId}'.");
        }
        var elemBytes = precision switch
        {
            PrecisionFp32 => 4,
            PrecisionFp16 => 2,
            _ => throw new InvalidDataException($"Unknown precision tag {precision} in head '{headRef.HeadId}'."),
        };
        var payloadBytes = (long)(weightCount + biasCount) * elemBytes;
        if (span.Length != HeaderBytes + payloadBytes + (version >= FormatVersion ? MetadataDigestBytes : 0L))
        {
            throw new InvalidDataException($"Corrupt weight blob payload length for head '{headRef.HeadId}'.");
        }
        if (version >= FormatVersion && !CryptographicOperations.FixedTimeEquals(ComputeMetadataDigest(headRef), span.Slice((int)(HeaderBytes + payloadBytes), MetadataDigestBytes)))
        {
            throw new InvalidDataException($"CompiledHead metadata digest mismatch for head '{headRef.HeadId}'.");
        }
    }

    private static CompiledDecisionHead BuildHead(CompiledHeadBlobRef headRef, float[] weights, float[] biases)
    {
        var kind = Enum.TryParse<HeadKind>(headRef.HeadKind, ignoreCase: true, out var parsed) ? parsed : HeadKind.CosineAbstention;
        var tag = new VectorTag(headRef.VectorTagProfile, Math.Max(1, headRef.ReaderRevision), headRef.Representation, Math.Max(1, headRef.Dimensions), ["context"]);
        var actions = headRef.Actions ?? [];
        var sha = CompiledDecisionHead.ComputeWeightsSha256(kind, tag, actions, weights, biases, headRef.Temperature, headRef.AbstentionThreshold);
        return new(headRef.HeadId, headRef.Domain, kind, tag, actions, weights, biases, headRef.Temperature, headRef.AbstentionThreshold, headRef.ReportEce, headRef.IsCalibrated, sha);
    }
}
