using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class OsKnowledgeIngestorFacts
{
    [Theory]
    [InlineData("Unlock pin-vault entry github-pat")]
    [InlineData("Secret ref pinvault://ci-runner-token")]
    [InlineData("-----BEGIN OPENSSH PRIVATE KEY-----")]
    [InlineData("AWS key AKIAIOSFODNN7EXAMPLE")]
    [InlineData("SSN 123-45-6789")]
    public async Task PreEmbedVaultAndPiiGateBlocksLeaksBeforeAnyPortOrEmbedder(string sensitiveText)
    {
        var state = new FakeStateStore();
        var vector = new FakeVectorStore();
        var graph = new FakeGraphStore();
        var embedder = new CountingEmbedder();
        var ingestor = new OsKnowledgeIngestor(state, vector, graph, embedder);

        var envelope = new KnowledgeEnvelope(
            BrainId: "owner",
            SourceId: "src-secret-1",
            SourceKind: "fact",
            Collection: "knowledge",
            Title: "Sensitive note",
            Text: sensitiveText,
            OccurredAt: DateTimeOffset.UtcNow);

        var result = await ingestor.IngestAsync(envelope, TestContext.Current.CancellationToken);

        Assert.Equal(KnowledgeIngestStatus.RejectedVaultOrPii, result.Status);
        Assert.False(result.StateWritten);
        Assert.False(result.VectorWritten);
        Assert.False(result.GraphWritten);
        Assert.Equal(0, embedder.CallCount);
        Assert.Empty(state.Records);
        Assert.Empty(vector.Entries);
        Assert.Empty(graph.Nodes);
    }

    [Fact]
    public async Task IngestAsyncDeduplicatesByContentSha256AndFansOutAtomicallyToThreePorts()
    {
        var state = new FakeStateStore();
        var vector = new FakeVectorStore();
        var graph = new FakeGraphStore();
        var embedder = new CountingEmbedder();
        var ingestor = new OsKnowledgeIngestor(state, vector, graph, embedder);

        var envelope = new KnowledgeEnvelope(
            BrainId: "owner",
            SourceId: "ep-100",
            SourceKind: "episode",
            Collection: "brain_episodic_summaries",
            Title: "Architecture sync",
            Text: "Decided to route all memory writes through IOsKnowledgeIngestor.",
            OccurredAt: DateTimeOffset.UtcNow,
            GraphNodes: [new KnowledgeGraphNode("ep-100", ["Episode"], new Dictionary<string, string> { ["title"] = "Architecture sync" })],
            GraphEdges: [new KnowledgeGraphEdge("ep-100", "topic:memory", "ABOUT", 0.9f)]);

        var first = await ingestor.IngestAsync(envelope, TestContext.Current.CancellationToken);
        var second = await ingestor.IngestAsync(envelope with { SourceId = "ep-100-dup" }, TestContext.Current.CancellationToken);

        Assert.Equal(KnowledgeIngestStatus.Ingested, first.Status);
        Assert.True(first.StateWritten);
        Assert.True(first.VectorWritten);
        Assert.True(first.GraphWritten);
        Assert.Equal(1, embedder.CallCount);
        Assert.Single(vector.Entries);
        Assert.Single(graph.Nodes);
        Assert.Single(graph.Edges);

        Assert.Equal(KnowledgeIngestStatus.Deduplicated, second.Status);
        Assert.Equal(first.ContentSha256, second.ContentSha256);
        Assert.Equal(1, embedder.CallCount);
        Assert.Single(vector.Entries);
    }

    private sealed class CountingEmbedder : IMemoryEmbedder
    {
        public int CallCount { get; private set; }

        public Task<float[]> EmbedAsync(string text, CancellationToken ct = default)
        {
            CallCount++;
            return Task.FromResult(HybridMemoryEmbedder.LocalDeterministicEmbed(text));
        }
    }

    private sealed class FakeStateStore : IBrainStateStore
    {
        public ConcurrentDictionary<string, byte[]> Records { get; } = new(StringComparer.Ordinal);

        public ValueTask<StoredStateRecord?> ReadRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, CancellationToken ct = default)
            => ValueTask.FromResult(Records.TryGetValue($"{brain.Value}|{storeName}|{ownerKey}|{stateName}", out var bytes)
                ? new StoredStateRecord(bytes, 1, null, new BrainRecordStamp(true, 1, null))
                : null);

        public ValueTask<BrainRecordStamp> WriteRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, ReadOnlyMemory<byte> payload, string? stateType, BrainRecordStamp expected, CancellationToken ct = default)
        {
            Records[$"{brain.Value}|{storeName}|{ownerKey}|{stateName}"] = payload.ToArray();
            return ValueTask.FromResult(new BrainRecordStamp(true, 1, null));
        }

        public ValueTask<BrainRecordStamp> ClearRecordAsync(BrainId brain, string storeName, string ownerKey, string stateName, BrainRecordStamp expected, CancellationToken ct = default)
            => ValueTask.FromResult(default(BrainRecordStamp));

        public ValueTask AppendWalSegmentAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> segmentBytes, CancellationToken ct = default) => ValueTask.CompletedTask;
        public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadWalSegmentsAsync(BrainId brain, string grainType, string grainKey, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default) { await Task.CompletedTask; yield break; }
        public ValueTask ReplaceWalSnapshotAsync(BrainId brain, string grainType, string grainKey, ReadOnlyMemory<byte> compactedSnapshot, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default) => ValueTask.FromResult<IReadOnlyList<(string, byte[])>>([]);
        public ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class FakeVectorStore : IBrainVectorStore
    {
        public List<VectorCompassEntry> Entries { get; } = [];

        public ValueTask UpsertBatchAsync(BrainId brain, string collection, IReadOnlyList<VectorCompassEntry> entries, CancellationToken ct = default)
        {
            Entries.AddRange(entries);
            return ValueTask.CompletedTask;
        }

        public ValueTask<IReadOnlyList<VectorCompassHit>> SearchTopKAsync(BrainId brain, string? collection, ReadOnlyMemory<float> queryVector, string? lexicalQuery, VectorCompassFilter? filter, int topK, CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<VectorCompassHit>>([]);

        public ValueTask InhibitEntryAsync(BrainId brain, string entryId, long inhibitedAtUnixMs, CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class FakeGraphStore : IBrainGraphStore
    {
        public List<GraphNodeRecord> Nodes { get; } = [];
        public List<GraphEdgeRecord> Edges { get; } = [];

        public ValueTask UpsertGraphBatchAsync(BrainId brain, IReadOnlyList<GraphNodeRecord> nodes, IReadOnlyList<GraphEdgeRecord> edges, CancellationToken ct = default)
        {
            Nodes.AddRange(nodes);
            Edges.AddRange(edges);
            return ValueTask.CompletedTask;
        }

        public ValueTask<GraphQueryRows> QueryAsync(BrainId brain, string query, IReadOnlyDictionary<string, object?>? parameters, GraphQueryLimits limits, CancellationToken ct = default)
            => ValueTask.FromResult(new GraphQueryRows([], [], 0));

        public ValueTask<IReadOnlyList<GraphEdgeRecord>> LoadWorkingEdgesAsync(BrainId brain, int maxEdges, CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<GraphEdgeRecord>>(Edges);
    }
}
