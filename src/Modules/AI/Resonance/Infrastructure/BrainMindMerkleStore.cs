using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;

namespace IntoChat.OS.Modules.AI.Resonance.Infrastructure;

internal sealed class BrainMindMerkleStore(
    IBrainVectorStore? vectorStore,
    IBrainCasStore? casStore,
    IBrainStateStore? stateStore,
    TimeProvider clock)
{
    private const int FastCdcChunkMin = 4096;
    private const int FastCdcChunkMax = 32768;

    public async ValueTask<ConsciousnessDagCommit> CommitMerkleSnapshotAsync(
        BrainId brain, string normalizedBrainId, byte[] csrBytes, string? parentCid, long tick, int nodeCount, int edgeCount, int newlyPromotedRules, CancellationToken ct)
    {
        var shardRanges = ChunkContentDefined(csrBytes);
        var shardCids = new string[shardRanges.Count];
        for (var i = 0; i < shardRanges.Count; i++)
        {
            var slice = csrBytes.AsMemory(shardRanges[i].Offset, shardRanges[i].Length);
            var cid = Convert.ToHexStringLower(SHA256.HashData(slice.Span));
            shardCids[i] = cid;
            if (casStore is not null && !await casStore.HasShardAsync(cid, ct))
            {
                await casStore.PutShardAsync(cid, slice, ct);
            }
        }

        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var commitMaterial = $"{normalizedBrainId}|{parentCid ?? "root"}|{tick}|{string.Join(',', shardCids)}";
        var commitCid = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(commitMaterial)));
        var commit = new ConsciousnessDagCommit(commitCid, parentCid, tick, nowMs, nodeCount, edgeCount, newlyPromotedRules, shardCids);
        var commitJson = JsonSerializer.Serialize(commit, ResonanceCheckpointJsonContext.Default.ConsciousnessDagCommit);

        if (stateStore is not null)
        {
            await stateStore.AppendWalSegmentAsync(brain, BrainMindRepository.GiStateGrainType, BrainMindRepository.CommitsJournalKey, Encoding.UTF8.GetBytes(commitJson), ct);
        }

        if (vectorStore is not null)
        {
            var meta = stateStore is null ? new Dictionary<string, string>(StringComparer.Ordinal) { ["commitJson"] = commitJson } : null;
            await vectorStore.UpsertBatchAsync(brain, BrainMindRepository.CommitsJournalKey, [new VectorCompassEntry($"commit:{commitCid}", "dag_commit", commitCid[..12], commitMaterial, HybridMemoryEmbedder.LocalDeterministicEmbed(commitCid), nowMs, meta)], ct);
        }

        return commit;
    }

    public async ValueTask<byte[]?> TryAssembleMerkleCommitBytesAsync(ConsciousnessDagCommit commit, CancellationToken ct)
    {
        if (casStore is null) { return null; }
        using var assembled = new MemoryStream();
        foreach (var shardCid in commit.ShardCids)
        {
            var shardBytes = await casStore.GetShardAsync(shardCid, ct);
            if (shardBytes is null) { return null; }
            assembled.Write(shardBytes, 0, shardBytes.Length);
        }

        return assembled.ToArray();
    }

    private static List<(int Offset, int Length)> ChunkContentDefined(ReadOnlySpan<byte> data)
    {
        if (data.Length <= FastCdcChunkMin) { return [(0, data.Length)]; }
        var chunks = new List<(int, int)>();
        var offset = 0;
        while (offset < data.Length)
        {
            var rem = data.Length - offset;
            if (rem <= FastCdcChunkMin) { chunks.Add((offset, rem)); break; }
            var pos = offset + FastCdcChunkMin;
            var limit = offset + Math.Min(FastCdcChunkMax, rem);
            uint rolling = 0;
            while (pos < limit)
            {
                rolling = ((rolling << 5) + rolling) ^ data[pos];
                pos++;
                if ((rolling & 0x1FFFU) == 0) { break; }
            }

            chunks.Add((offset, pos - offset));
            offset = pos;
        }

        return chunks;
    }
}
