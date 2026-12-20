using System.Buffers.Binary;
using System.Numerics;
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

internal static class GraphBCsrBinaryCodec
{
    public const uint CsrMagic = 0x53434247;
    public const ushort CsrFormatVersion = 1;
    private const int HeaderSize = 32;
    private const int NodeRecordSize = 36;
    private const int EdgeRecordSize = 16;

    public static byte[] Encode(
        long tick, int nodeCount, CsrKnotSlot[] nodes, CsrKnotMeta[] meta, int csrEdgeCount, SynapticEdge[] csrEdges,
        int estimatedStringSlabBytes, IReadOnlyList<StablePattern> patterns, IEnumerable<RuleExpression> rules,
        IReadOnlyDictionary<string, List<string>> ruleGovernedNodes, string? parentMerkleCommitCid)
    {
        var tailBytes = SerializeTail(patterns, rules, ruleGovernedNodes, parentMerkleCommitCid);
        using var strStream = new MemoryStream(estimatedStringSlabBytes + 256);
        var nodeRecords = EncodeNodes(nodeCount, nodes, meta, strStream);
        var strBytes = strStream.ToArray();
        var edgeBytesLen = csrEdgeCount * EdgeRecordSize;
        var buffer = new byte[HeaderSize + nodeRecords.Length + edgeBytesLen + strBytes.Length + tailBytes.Length];
        WriteHeader(buffer.AsSpan(0, HeaderSize), tick, nodeCount, csrEdgeCount, strBytes.Length, tailBytes.Length);
        var offset = HeaderSize;
        Buffer.BlockCopy(nodeRecords, 0, buffer, offset, nodeRecords.Length);
        offset += nodeRecords.Length;
        EncodeEdges(buffer.AsSpan(offset, edgeBytesLen), csrEdgeCount, csrEdges);
        offset += edgeBytesLen;
        Buffer.BlockCopy(strBytes, 0, buffer, offset, strBytes.Length);
        Buffer.BlockCopy(tailBytes, 0, buffer, offset + strBytes.Length, tailBytes.Length);
        return buffer;
    }

    private static byte[] SerializeTail(
        IReadOnlyList<StablePattern> patterns, IEnumerable<RuleExpression> rules,
        IReadOnlyDictionary<string, List<string>> ruleGovernedNodes, string? parentMerkleCommitCid)
    {
        var governedCopy = ruleGovernedNodes.ToDictionary(static kv => kv.Key, static kv => new List<string>(kv.Value), StringComparer.Ordinal);
        var tail = new CsrPersistedTail([.. patterns], [.. rules], parentMerkleCommitCid, governedCopy);
        return JsonSerializer.SerializeToUtf8Bytes(tail, ResonanceCsrJsonContext.Default.CsrPersistedTail);
    }

    private static byte[] EncodeNodes(int nodeCount, CsrKnotSlot[] nodes, CsrKnotMeta[] meta, MemoryStream strStream)
    {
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
        return nodeRecords;
    }

    private static void WriteHeader(Span<byte> hdr, long tick, int nodeCount, int csrEdgeCount, int strLen, int tailLen)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(hdr[0..4], CsrMagic);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[4..6], CsrFormatVersion);
        BinaryPrimitives.WriteUInt16LittleEndian(hdr[6..8], 0);
        BinaryPrimitives.WriteInt64LittleEndian(hdr[8..16], tick);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[16..20], nodeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[20..24], csrEdgeCount);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[24..28], strLen);
        BinaryPrimitives.WriteInt32LittleEndian(hdr[28..32], tailLen);
    }

    private static void EncodeEdges(Span<byte> dest, int csrEdgeCount, SynapticEdge[] csrEdges)
    {
        for (var e = 0; e < csrEdgeCount; e++)
        {
            var es = dest.Slice(e * EdgeRecordSize, EdgeRecordSize);
            var edge = csrEdges[e];
            BinaryPrimitives.WriteInt32LittleEndian(es[0..4], edge.TargetIndex);
            BinaryPrimitives.WriteInt32LittleEndian(es[4..8], BitConverter.SingleToInt32Bits(edge.Weight));
            BinaryPrimitives.WriteInt32LittleEndian(es[8..12], edge.CoActivationCount);
            BinaryPrimitives.WriteInt32LittleEndian(es[12..16], edge.LastUpdatedTick);
        }
    }

    public static DecodedCsrGraph Decode(ReadOnlySpan<byte> raw)
    {
        var (tick, nodeCount, edgeCount, strBytesLen, tailBytesLen) = ReadHeader(raw);
        var cap = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(64, nodeCount));
        var nodes = new CsrKnotSlot[cap];
        var meta = new CsrKnotMeta[cap];
        var indexById = new Dictionary<string, int>(nodeCount, StringComparer.Ordinal);
        int nodesByteLen = nodeCount * NodeRecordSize, edgesByteLen = edgeCount * EdgeRecordSize;
        var strSpan = raw.Slice(HeaderSize + nodesByteLen + edgesByteLen, strBytesLen);
        var stringSlab = new byte[Math.Max(2048, strBytesLen)];
        strSpan.CopyTo(stringSlab);
        DecodeNodes(raw.Slice(HeaderSize, nodesByteLen), strSpan, nodeCount, nodes, meta, indexById);
        var csrEdges = DecodeEdges(raw.Slice(HeaderSize + nodesByteLen, edgesByteLen), edgeCount);
        var tail = DecodeTail(raw.Slice(HeaderSize + nodesByteLen + edgesByteLen + strBytesLen, tailBytesLen));
        return new DecodedCsrGraph(tick, nodeCount, cap, nodes, meta, indexById, edgeCount, csrEdges, stringSlab, strBytesLen, tail);
    }

    private static (long Tick, int NodeCount, int EdgeCount, int StrLen, int TailLen) ReadHeader(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(raw[0..4]) != CsrMagic)
        {
            throw new InvalidDataException("Invalid Graph B CSR snapshot magic header.");
        }
        var version = BinaryPrimitives.ReadUInt16LittleEndian(raw[4..6]);
        if (version != CsrFormatVersion) { throw new InvalidDataException($"Unsupported Graph B CSR format version {version}."); }
        var tick = BinaryPrimitives.ReadInt64LittleEndian(raw[8..16]);
        var nodeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[16..20]);
        var edgeCount = BinaryPrimitives.ReadInt32LittleEndian(raw[20..24]);
        var strBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[24..28]);
        var tailBytesLen = BinaryPrimitives.ReadInt32LittleEndian(raw[28..32]);
        if (nodeCount < 0 || edgeCount < 0 || strBytesLen < 0 || tailBytesLen < 0
            || HeaderSize + (nodeCount * NodeRecordSize) + (edgeCount * EdgeRecordSize) + strBytesLen + tailBytesLen > raw.Length)
        {
            throw new InvalidDataException("Corrupted Graph B CSR snapshot section lengths.");
        }
        return (tick, nodeCount, edgeCount, strBytesLen, tailBytesLen);
    }

    private static void DecodeNodes(
        ReadOnlySpan<byte> nodesSpan, ReadOnlySpan<byte> strSpan, int nodeCount,
        CsrKnotSlot[] nodes, CsrKnotMeta[] meta, Dictionary<string, int> indexById)
    {
        for (var i = 0; i < nodeCount; i++)
        {
            var ns = nodesSpan.Slice(i * NodeRecordSize, NodeRecordSize);
            var idOff = BinaryPrimitives.ReadInt32LittleEndian(ns[0..4]);
            var idLen = BinaryPrimitives.ReadUInt16LittleEndian(ns[4..6]);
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
                StaticEdgeStart = BinaryPrimitives.ReadInt32LittleEndian(ns[8..12]),
                StaticEdgeCount = BinaryPrimitives.ReadInt32LittleEndian(ns[12..16]),
                BaselineBias = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(ns[16..20])),
                TimestampUnixMs = BinaryPrimitives.ReadInt64LittleEndian(ns[20..28]),
            };
            meta[i] = new CsrKnotMeta { Id = id, Kind = (KnotKind)ns[6], HierarchyLevel = ns[7], Modality = mod, Anchor = anc };
            indexById[id] = i;
        }
    }

    private static SynapticEdge[] DecodeEdges(ReadOnlySpan<byte> edgesSpan, int edgeCount)
    {
        if (edgeCount == 0) { return []; }
        var csrEdges = new SynapticEdge[edgeCount];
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
        return csrEdges;
    }

    private static CsrPersistedTail? DecodeTail(ReadOnlySpan<byte> tailSpan)
    {
        if (tailSpan.IsEmpty) { return null; }
        var tail = JsonSerializer.Deserialize(tailSpan, ResonanceCsrJsonContext.Default.CsrPersistedTail);
        if (tail is null) { return null; }
        var patterns = (tail.Patterns ?? []).Select(static p => p.KnotIds is null ? p with { KnotIds = [] } : p).ToList();
        var rules = (tail.Rules ?? []).Select(static r => r.ContextBindings is null ? r with { ContextBindings = new Dictionary<string, string>(StringComparer.Ordinal) } : r).ToList();
        return tail with { Patterns = patterns, Rules = rules };
    }

    private static (int Offset, int Length) WriteSlabString(MemoryStream stream, string? value)
    {
        if (string.IsNullOrEmpty(value)) { return ((int)stream.Position, 0); }
        var offset = (int)stream.Position;
        var bytes = Encoding.UTF8.GetBytes(value);
        stream.Write(bytes, 0, bytes.Length);
        return (offset, bytes.Length);
    }
}

internal sealed record DecodedCsrGraph(
    long Tick, int NodeCount, int Capacity, CsrKnotSlot[] Nodes, CsrKnotMeta[] Meta,
    Dictionary<string, int> IndexById, int EdgeCount, SynapticEdge[] CsrEdges,
    byte[] StringSlab, int StringSlabUsed, CsrPersistedTail? Tail);
