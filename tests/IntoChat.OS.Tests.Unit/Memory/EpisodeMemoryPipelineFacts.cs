using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Tests.Unit.Memory;

public sealed class EpisodeMemoryPipelineFacts
{
    private sealed class RecordingRelateGraph : IRelateGraph
    {
        private static readonly RelateQueryResult EmptyResult = new([], [], 0, 0, 0, 0, 0, 0, null, false);
        public List<(string Label, string Key, Dictionary<string, object?> Props)> Nodes { get; } = [];
        public List<(string FromLabel, string FromKey, string Rel, string ToLabel, string ToKey)> Edges { get; } = [];

        public Task<RelateQueryResult> QueryRead(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
        {
            if (cypher.Contains("MATCH (p:Preference)", StringComparison.Ordinal))
            {
                var rows = Nodes
                    .Where(static n => n.Label == "Preference")
                    .Select(static n => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["text"] = n.Props.GetValueOrDefault("text") })
                    .ToArray();
                return Task.FromResult(new RelateQueryResult(["text"], rows, 0, 0, 0, 0, 0, 0, null, false));
            }

            if (cypher.Contains("MATCH (p:Person)-[:PARTICIPATED_IN]->(e:Episode)", StringComparison.Ordinal))
            {
                var q = parameters?.GetValueOrDefault("q")?.ToString() ?? string.Empty;
                var rows = Nodes
                    .Where(n => n.Label == "Episode" && (
                        (n.Props.GetValueOrDefault("title")?.ToString()?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                        (n.Props.GetValueOrDefault("summary")?.ToString()?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)))
                    .Select(static n => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?>
                    {
                        ["title"] = n.Props.GetValueOrDefault("title"),
                        ["summary"] = n.Props.GetValueOrDefault("summary"),
                    })
                    .ToArray();
                return Task.FromResult(new RelateQueryResult(["title", "summary"], rows, 0, 0, 0, 0, 0, 0, null, false));
            }

            return Task.FromResult(EmptyResult);
        }

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(EmptyResult);

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => QueryRead(cypher, parameters, bounds.MaxRows, ct);

        public Task<RelateQueryResult> UpsertNodeAsync(string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            var dict = properties is null ? [] : properties.ToDictionary(static kv => kv.Key, static kv => kv.Value);
            dict[keyProperty] = keyValue;
            Nodes.RemoveAll(x => x.Label == label && x.Key == keyValue.ToString());
            Nodes.Add((label, keyValue.ToString()!, dict));
            return Task.FromResult(EmptyResult);
        }

        public Task<RelateQueryResult> UpsertRelationshipAsync(string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            Edges.Add((fromLabel, fromKeyValue.ToString() ?? string.Empty, relationshipType, toLabel, toKeyValue.ToString() ?? string.Empty));
            return Task.FromResult(EmptyResult);
        }

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxEdges = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), false, null));
    }

    [Fact]
    public async Task FriendCallToday_IsRecalledImmediatelyInSoloInoQuery_WithStrictBrainAndTrustIsolation()
    {
        var ct = TestContext.Current.CancellationToken;
        var index = new LocalHybridVectorMemoryIndex();
        var pipeline = new EpisodeMemoryPipeline(index, global::Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var vadymGraph = new RecordingRelateGraph();
        var alexGraph = new RecordingRelateGraph();
        var now = new DateTimeOffset(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);

        var vadymEpisode = new MemoryEpisodeInput(
            EpisodeId: "call-room-42",
            ConversationId: "conv-friend-alex",
            Kind: MemorySourceKind.VoiceVideoCall,
            Trust: MemoryTrustLevel.SharedParticipant,
            Title: "Call with Alex",
            StartedAt: now.AddMinutes(-20),
            EndedAt: now.AddMinutes(-2),
            Participants: ["Vadym", "Alex", "Ino"],
            Chunks:
            [
                new MemoryTurnChunkInput("u1", "vadym", "Vadym", IsOwner: true, "I prefer concise TypeScript examples for API specs. We decided to ship shareable call links on Friday.", now.AddMinutes(-18)),
                new MemoryTurnChunkInput("u2", "alex", "Alex", IsOwner: false, "I prefer verbose Java XML configs. I will send the Qdrant migration checklist tomorrow.", now.AddMinutes(-12)),
            ]);

        var ingest = await pipeline.RecordEpisodeAsync("brain-vadym", vadymEpisode, vadymGraph, ct: ct);

        Assert.Equal(1, ingest.SummaryVectorsUpserted);
        Assert.True(ingest.TranscriptChunksUpserted >= 1);
        Assert.Contains(ingest.Decisions, static d => d.Contains("shareable call links", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ingest.ActionItems, static a => a.Contains("Qdrant migration checklist", StringComparison.OrdinalIgnoreCase));

        // Trust invariant: Owner's preference is learned; friend Alex's preference is NEVER promoted into Vadym's preferences.
        var learnedPref = Assert.Single(ingest.LearnedOwnerPreferences);
        Assert.Contains("concise TypeScript", learnedPref, StringComparison.Ordinal);
        Assert.DoesNotContain(vadymGraph.Nodes, static n => n.Label == "Preference" && (n.Props.GetValueOrDefault("text")?.ToString()?.Contains("Java", StringComparison.OrdinalIgnoreCase) ?? false));

        // Multi-party fan-out: Alex's own brain gets his own copy where Alex IS the owner.
        var alexEpisode = vadymEpisode with
        {
            Chunks =
            [
                vadymEpisode.Chunks[0] with { IsOwner = false },
                vadymEpisode.Chunks[1] with { IsOwner = true },
            ],
        };
        var alexIngest = await pipeline.RecordEpisodeAsync("brain-alex", alexEpisode, alexGraph, ct: ct);
        Assert.Contains("verbose Java XML", Assert.Single(alexIngest.LearnedOwnerPreferences), StringComparison.Ordinal);

        // Next 1:1 turn with Ino: "What did we talk about today with Alex?"
        var recall = await pipeline.BuildTurnContextAsync(
            "brain-vadym",
            "What did we talk about today with Alex?",
            now,
            vadymGraph,
            limit: 8,
            ct);

        Assert.Contains(recall.LearnedPreferences, static p => p.Contains("concise TypeScript", StringComparison.Ordinal));
        Assert.NotEmpty(recall.EpisodicHits);
        Assert.Contains(recall.EpisodicHits, static h =>
            h.Title.Contains("Call with Alex", StringComparison.Ordinal)
            && h.Snippet.Contains("shareable call links", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(recall.GraphContextLines, static g => g.Contains("Call with Alex", StringComparison.Ordinal));

        // Stranger brain sees zero hits.
        var strangerRecall = await pipeline.BuildTurnContextAsync("brain-stranger", "What did we talk about today with Alex?", now, graph: null, limit: 8, ct);
        Assert.Empty(strangerRecall.EpisodicHits);
    }
}
