using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DigitalBrain.Graph;

internal sealed record CsrPersistedTail(
    List<StablePattern> Patterns,
    List<RuleExpression> Rules,
    string? ParentMerkleCommitCid,
    Dictionary<string, List<string>>? RuleGovernedNodes = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(CsrPersistedTail))]
internal sealed partial class ResonanceCsrJsonContext : JsonSerializerContext;

/// <summary>
/// Little-endian binary codec (<c>GBCS</c> v1) for <see cref="ResonanceArena"/> snapshots (&lt; 100 ms cold boot hydration,
/// separated cleanly from hot CSR wave propagation &amp; Hebbian learning math).
/// </summary>
internal static class GraphBCsrBinaryCodec
{
    public const uint CsrMagic = 0x53434247; // 'GBCS'
    public const ushort CsrFormatVersion = 1;
    private const int HeaderSize = 32;
    private const int NodeRecordSize = 36;
    private const int EdgeRecordSize = 16;

    public static byte[] Encode(
        long tick,
        int nodeCount,
        CsrKnotSlot[] nodes,
        CsrKnotMeta[] meta,
        int csrEdgeCount,
        SynapticEdge[] csrEdges,
        int estimatedStringSlabBytes,
        IReadOnlyList<StablePattern> patterns,
        IEnumerable<RuleExpression> rules,
        IReadOnlyDictionary<string, List<string>> ruleGovernedNodes,
        string? parentMerkleCommitCid)
    {
        var governedCopy = ruleGovernedNodes.ToDictionary(
            static kv => kv.Key,
            static kv => new List<string>(kv.Value),
            StringComparer.Ordinal);
        var tail = new CsrPersistedTail([.. patterns], [.. rules], parentMerkleCommitCid, governedCopy);
        var tailBytes = JsonSerializer.SerializeToUtf8Bytes(tail, ResonanceCsrJsonContext.Default.CsrPersistedTail);

        using var strStream = new MemoryStream(estimatedStringSlabBytes + 256);
        var nodeRecords = new byte[nodeCount * NodeRecordSize];

        for (var i = 0; i < nodeCount; i++)
        {
            var slot = nodes[i];
            var m = meta[i];
            var (idOff, idLen) = WriteSlabString(strStream, m.Id);
            var (modOff, modLen) = WriteSlabString(strStream, m.Modality);
            var (_, ancLen) = WriteSlabString(strStream, m.Anchor);

            var span = nodeRecords.AsSpan(i * NodeRecordSize, NodeRecordSize);
            BinaryPrimitives.WriteInt32LittleEndian(span[0..4], idOff);
            BinaryPrimitives.WriteUInt16LittleEndian(span[4..6], (ushort)idLen);
            span[6] = (byte)m.Kind;
            span[7] = m.HierarchyLevel;
            BinaryPrimitives.WriteInt32LittleEndian(span[8..12], slot.StaticEdgeStart);
            BinaryPrimitives.WriteInt32LittleEndian(span[12..16], slot.StaticEdgeCount);
            BinaryPrimitives.WriteInt32LittleEndian(span[16..20], BitConverter.SingleToInt32Bits(slot.BaselineBias));
            BinaryPrimitives.WriteInt64LittleEndian(span[20..28], slot.TimestampUnixMs);
            BinaryPrimitives.WriteInt32LittleEndian(span[28..32], modLen > 0 ? modOff : -1);
            BinaryPrimitives.WriteUInt16LittleEndian(span[32..34], (ushort)modLen);
            BinaryPrimitives.WriteUInt16LittleEndian(span[34..36], (ushort)ancLen);
        }

        var strBytes = strStream.ToArray();
        var edgeBytesLen = csrEdgeCount * EdgeRecordSize;
        var totalLen = HeaderSize + nodeRecords.Length + edgeBytesLen + strBytes.Length + tailBytes.Length;
        var buffer = new byte[totalLen];

        var hdr = buffer.AsSpan(0, HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[0..4], CsrMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[4..6], CsrFormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[6..8], 0);
        BinaryPrimitives.WriteInt64LittleEndian(hdr[8..16], tick);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[16..20], nodeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[20..24], csrEdgeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[24..28], strBytes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[28..32], tailBytes.Length);

        var offset = HeaderSize;
        Buffer.BlockCopy(nodeRecords, 0, buffer, offset, nodeRecords.Length);
        offset += nodeRecords.Length;

        for (var e = 0; e < csrEdgeCount; e++)
        {
            var es = buffer.AsSpan(offset + (e * EdgeRecordSize), EdgeRecordSize);
            var edge = csrEdges[e];
            BinaryPrimitives.WriteInt32LittleEndian(es[0..4], edge.TargetIndex);
            BinaryPrimitives.WriteInt32LittleEndian(es[4..8], BitConverter.SingleToInt32Bits(edge.Weight));
            BinaryPrimitives.WriteInt32LittleEndian(es[8..12], edge.CoActivationCount);
            BinaryPrimitives.WriteInt32LittleEndian(es[12..16], edge.LastUpdatedTick);
        }

        offset += edgeBytesLen;
        Buffer.BlockCopy(strBytes, 0, buffer, offset, strBytes.Length);
        offset += strBytes.Length;
        Buffer.BlockCopy(tailBytes, 0, buffer, offset, tailBytes.Length);
        return buffer;
    }

    public static DecodedCsrGraph Decode(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(raw[0..4]) != CsrMagic)
        {
            throw new InvalidDataException("Invalid Graph B CSR snapshot magic header.");
        }

        var version = BinaryPrimitives.ReadUInt16LittleEndian(raw[4..6]);
        if (version != CsrFormatVersion)
        {
            throw new InvalidDataException($"Unsupported Graph B CSR format version {version}.");
        }

        var tick = BinaryPrimitives.ReadInt64LittleEndian(raw[8..16]);
        var nodeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[16..20]);
        var edgeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[20..24]);
        var strBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[24..28]);
        var tailBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[28..32]);

        var nodesByteLen = nodeCount * NodeRecordSize;
        var edgesByteLen = edgeCount * EdgeRecordSize;
        if (nodeCount < 0 || edgeCount < 0 || strBytesLen < 0 || tailBytesLen < 0
            || HeaderSize + nodesByteLen + edgesByteLen + strBytesLen + tailBytesLen > raw.Length)
        {
            throw new InvalidDataException("Corrupted Graph B CSR snapshot section lengths.");
        }

        var cap = Math.Max(64, NextPowerOfTwo(nodeCount));
        var nodes = new CsrKnotSlot[cap];
        var meta = new CsrKnotMeta[cap];
        var indexById = new Dictionary<string, int>(nodeCount, StringComparer.Ordinal);
        var csrEdges = edgeCount == 0 ? [] : new SynapticEdge[edgeCount];

        var nodesSpan = raw.Slice(HeaderSize, nodesByteLen);
        var edgesSpan = raw.Slice(HeaderSize + nodesByteLen, edgesByteLen);
        var strSpan = raw.Slice(HeaderSize + nodesByteLen + edgesByteLen, strBytesLen);
        var tailSpan = raw.Slice(HeaderSize + nodesByteLen + edgesByteLen + strBytesLen, tailBytesLen);

        var stringSlab = new byte[Math.Max(2048, strBytesLen)];
        strSpan.CopyTo(stringSlab);

        for (var i = 0; i < nodeCount; i++)
        {
            var ns = nodesSpan.Slice(i * NodeRecordSize, NodeRecordSize);
            var idOff = BinaryPrimitives.ReadInt32LittleEndian(ns[0..4]);
            var idLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[4..6]);
            var kind = (KnotKind)ns[6];
            var level = ns[7];
            var edgeStart = BinaryPrimitives.ReadInt32LittleEndian(ns[8..12]);
            var edgeCnt = BinaryPrimitives.ReadInt32LittleEndian(ns[12..16]);
            var bias = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(ns[16..20]));
            var ts = BinaryPrimitives.ReadInt64LittleEndian(ns[20..28]);
            var modOff = BinaryPrimitives.ReadInt32LittleEndian(ns[28..32]);
            var modLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[32..34]);
            var ancLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[34..36]);

            var id = Encoding.UTF8.GetString(strSpan.Slice(idOff, idLen));
            var mod = modLen > 0 && modOff >= 0 ? Encoding.UTF8.GetString(strSpan.Slice(modOff, modLen)) : null;
            var ancOff = modLen > 0 && modOff >= 0 ? modOff + modLen : idOff + idLen;
            var anc = ancLen > 0 ? Encoding.UTF8.GetString(strSpan.Slice(ancOff, ancLen)) : null;

            nodes[i] = new CsrKnotSlot
            {
                IdStringOffset = idOff,
                IdStringLength = idLen,
                StaticEdgeStart = edgeStart,
                StaticEdgeCount = edgeCnt,
                Activation = 0f,
                BaselineBias = bias,
                TimestampUnixMs = ts,
            };
            meta[i] = new CsrKnotMeta
            {
                Id = id,
                Kind = kind,
                HierarchyLevel = level,
                Modality = mod,
                Anchor = anc,
            };
            indexById[id] = i;
        }

        for (var e = 0; e < edgeCount; e++)
        {
            var es = edgesSpan.Slice(e * EdgeRecordSize, EdgeRecordSize);
            csrEdges[e] = new SynapticEdge
            {
                TargetIndex = BinaryPrimitives.ReadInt32LittleEndian(es[0..4]),
                Weight = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(es[4..8])),
                CoActivationCount = BinaryPrimitives.ReadInt32LittleEndian(es[8..12]),
                LastUpdatedTick = BinaryPrimitives.ReadInt32LittleEndian(es[12..16]),
            };
        }

        var tail = tailBytesLen > 0
            ? JsonSerializer.Deserialize(tailSpan, ResonanceCsrJsonContext.Default.CsrPersistedTail)
            : null;
        if (tail is not null)
        {
            var normalizedPatterns = (tail.Patterns ?? [])
                .Select(static p => p.KnotIds is null ? p with { KnotIds = [] } : p)
                .ToList();
            var normalizedRules = (tail.Rules ?? [])
                .Select(static r => r.ContextBindings is null ? r with { ContextBindings = new Dictionary<string, string>(StringComparer.Ordinal) } : r)
                .ToList();
            tail = tail with { Patterns = normalizedPatterns, Rules = normalizedRules };
        }

        return new DecodedCsrGraph(
            tick,
            nodeCount,
            cap,
            nodes,
            meta,
            indexById,
            edgeCount,
            csrEdges,
            stringSlab,
            strBytesLen,
            tail);
    }

    private static (int Offset, int Length) WriteSlabString(MemoryStream stream, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return ((int)stream.Position, 0);
        }

        var offset = (int)stream.Position;
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
        return (offset, bytes.Length);
    }

    private static int NextPowerOfTwo(int v)
    {
        var p = 64;
        while (p < v)
        {
            p <<= 1;
        }

        return p;
    }
}

internal sealed record DecodedCsrGraph(
    long Tick,
    int NodeCount,
    int Capacity,
    CsrKnotSlot[] Nodes,
    CsrKnotMeta[] Meta,
    Dictionary<string, int> IndexById,
    int EdgeCount,
    SynapticEdge[] CsrEdges,
    byte[] StringSlab,
    int StringSlabUsed,
    CsrPersistedTail? Tail);
