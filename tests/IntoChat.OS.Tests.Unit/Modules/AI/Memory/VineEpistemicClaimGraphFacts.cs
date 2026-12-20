using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Memory;

public sealed class VineEpistemicClaimGraphFacts
{
    [Fact]
    public async Task FriendMeetingChanges_ConvergeRegardlessOfArrivalOrder_AndSupportAsOfTimeTravel()
    {
        var scopeKey = MemoryScope.Space("meeting-room-1").ToString();
        var tuesday = new DateTimeOffset(2026, 6, 2, 10, 0, 0, TimeSpan.Zero);
        var wednesday = new DateTimeOffset(2026, 6, 3, 14, 0, 0, TimeSpan.Zero);

        var tuesdayClaimId = EpistemicClaimGraph.DeterministicClaimId(scopeKey, "Launch", "Launch on Tuesday");
        var ownerQuestionId = EpistemicClaimGraph.DeterministicQuestionId(scopeKey, "Launch", "Who owns rollout?");

        var aliceChange = EpistemicClaimGraph.BuildMeetingChangeRecord(
            scopeKey, "call-42", "alice", "Launch",
            ["Launch on Tuesday"], ["Who owns rollout?"], tuesday);

        var bobChange = EpistemicClaimGraph.BuildMeetingChangeRecord(
            scopeKey, "call-42", "bob", "Launch",
            ["Launch on Thursday", "Bob owns rollout"], [], wednesday,
            supersedesByClaimId: new Dictionary<string, string> { ["Launch on Thursday"] = tuesdayClaimId },
            answersByQuestionId: new Dictionary<string, string> { ["Bob owns rollout"] = ownerQuestionId });

        var ct = TestContext.Current.CancellationToken;
        var aliceGraph = new InMemoryEpistemicRelateGraph();
        await EpistemicClaimGraph.ApplyChangeAsync(aliceGraph, aliceChange, ct);
        await EpistemicClaimGraph.ApplyChangeAsync(aliceGraph, bobChange, ct);

        var bobGraph = new InMemoryEpistemicRelateGraph();
        await EpistemicClaimGraph.ApplyChangeAsync(bobGraph, bobChange, ct);
        await EpistemicClaimGraph.ApplyChangeAsync(bobGraph, aliceChange, ct);

        var aliceNow = await EpistemicClaimGraph.QueryActiveContextAsync(aliceGraph, scopeKey, ct: ct);
        var bobNow = await EpistemicClaimGraph.QueryActiveContextAsync(bobGraph, scopeKey, ct: ct);

        Assert.Equal(
            aliceNow.ActiveClaims.Select(static c => c.ClaimId).OrderBy(static x => x),
            bobNow.ActiveClaims.Select(static c => c.ClaimId).OrderBy(static x => x));
        Assert.DoesNotContain(aliceNow.ActiveClaims, c => c.ClaimId == tuesdayClaimId);
        Assert.Contains(aliceNow.ActiveClaims, c => c.Statement == "Launch on Thursday");
        Assert.Empty(aliceNow.OpenQuestions);

        var asOfTuesday = await EpistemicClaimGraph.QueryActiveContextAsync(aliceGraph, scopeKey, asOfUnixMs: tuesday.ToUnixTimeMilliseconds(), ct: ct);
        Assert.Single(asOfTuesday.ActiveClaims, c => c.ClaimId == tuesdayClaimId);
        Assert.Single(asOfTuesday.OpenQuestions, q => q.QuestionId == ownerQuestionId);
    }

    [Fact]
    public async Task ContradictingClaims_SurfaceUntilOneIsSuperseded()
    {
        var scopeKey = MemoryScope.Space("design-sync").ToString();
        var t1 = new DateTimeOffset(2026, 6, 4, 9, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 6, 4, 10, 0, 0, TimeSpan.Zero);

        var claimAId = EpistemicClaimGraph.DeterministicClaimId(scopeKey, "Storage", "Use SQLite");
        var claimBId = EpistemicClaimGraph.DeterministicClaimId(scopeKey, "Storage", "Use Postgres");
        var graph = new InMemoryEpistemicRelateGraph();

        var initial = new EpistemicChangeRecord(
            "change:c1", scopeKey, "alice", t1.ToUnixTimeMilliseconds(),
            [
                new EpistemicClaim(claimAId, scopeKey, "Storage", "Use SQLite", "alice", "ep-1", t1.ToUnixTimeMilliseconds()),
                new EpistemicClaim(claimBId, scopeKey, "Storage", "Use Postgres", "bob", "ep-1", t1.ToUnixTimeMilliseconds()),
            ],
            [],
            [new EpistemicEdge(claimAId, "Claim", EpistemicRelationKind.Contradicts, claimBId, "Claim", "bob", t1.ToUnixTimeMilliseconds())],
            "hash-c1");
        var ct = TestContext.Current.CancellationToken;
        await EpistemicClaimGraph.ApplyChangeAsync(graph, initial, ct);

        var conflicted = await EpistemicClaimGraph.QueryActiveContextAsync(graph, scopeKey, ct: ct);
        Assert.Equal(2, conflicted.ContradictedClaims.Length);

        var resolution = EpistemicClaimGraph.BuildMeetingChangeRecord(
            scopeKey, "ep-2", "alice", "Storage",
            ["Use SQLite locally and Postgres in cloud"], [], t2,
            supersedesByClaimId: new Dictionary<string, string> { ["Use SQLite locally and Postgres in cloud"] = claimBId });
        await EpistemicClaimGraph.ApplyChangeAsync(graph, resolution, ct);

        var resolved = await EpistemicClaimGraph.QueryActiveContextAsync(graph, scopeKey, ct: ct);
        Assert.Empty(resolved.ContradictedClaims);
    }

    [Fact]
    public void MemoryScope_SpaceAndPack_RoundTripAndIsolateReadLattice()
    {
        var brain = MemoryScope.Brain;
        var space = MemoryScope.Space("meeting-room-1");
        var pack = MemoryScope.Pack("swe-dotnet");

        Assert.Equal("memory", brain.ToString());
        Assert.Equal("memory/spaces/meeting-room-1", space.ToString());
        Assert.Equal("memory/packs/swe-dotnet", pack.ToString());

        Assert.True(space.IsSharedSpace);
        Assert.False(space.IsPublicPack);
        Assert.True(pack.IsPublicPack);
        Assert.False(pack.IsSharedSpace);

        Assert.Equal([space, brain], space.ReadLattice());
        Assert.Equal([pack], pack.ReadLattice());
        Assert.True(space.MayRead(brain));
        Assert.False(pack.MayRead(brain));

        Assert.True(MemoryScope.TryParseKey("memory/spaces/meeting-room-1", out var parsedSpace));
        Assert.Equal(space, parsedSpace);
        Assert.True(MemoryScope.TryParseKey("memory/packs/swe-dotnet", out var parsedPack));
        Assert.Equal(pack, parsedPack);
    }

    private sealed class InMemoryEpistemicRelateGraph : IRelateGraph
    {
        private readonly Dictionary<(string Label, string Id), Dictionary<string, object?>> _nodes = new();
        private readonly HashSet<(string FromId, string RelType, string ToId)> _edges = new();

        public Task<RelateQueryResult> UpsertNodeAsync(
            string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            var id = keyValue.ToString() ?? string.Empty;
            var props = properties is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(properties);
            props[keyProperty] = keyValue;
            _nodes[(label, id)] = props;
            return Task.FromResult(new RelateQueryResult([], [], 0));
        }

        public Task<RelateQueryResult> UpsertRelationshipAsync(
            string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType,
            string toLabel, string toKeyProperty, object toKeyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
        {
            _edges.Add((fromKeyValue.ToString() ?? string.Empty, relationshipType, toKeyValue.ToString() ?? string.Empty));
            return Task.FromResult(new RelateQueryResult([], [], 0));
        }

        public Task<RelateQueryResult> QueryRead(
            string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
        {
            var scopeKey = parameters?.GetValueOrDefault("scopeKey")?.ToString() ?? string.Empty;
            var asOf = parameters?.GetValueOrDefault("asOf") is long l ? l : long.MaxValue;

            if (cypher.Contains("[:CONTRADICTS]", StringComparison.Ordinal))
            {
                return Task.FromResult(new RelateQueryResult([], QueryContradicted(scopeKey, asOf), 0));
            }
            if (cypher.Contains("(q:Question)", StringComparison.Ordinal))
            {
                return Task.FromResult(new RelateQueryResult([], QueryOpenQuestions(scopeKey, asOf), 0));
            }
            return Task.FromResult(new RelateQueryResult([], QueryActiveClaims(scopeKey, asOf), 0));
        }

        public Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
            => Task.FromResult(new RelateQueryResult([], [], 0));

        public Task<RelateQueryResult> QueryBoundedAsync(string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
            => QueryRead(cypher, parameters, bounds.MaxRows, ct);

        public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
            => Task.FromResult(new RelateGraphSnapshot([], [], new Dictionary<string, int>(), true));

        private bool IsClaimActive(string id, long asOf)
        {
            if (!_nodes.TryGetValue(("Claim", id), out var props) || ReadMs(props) > asOf) { return false; }
            return !_edges.Any(e => e.RelType == "REPLACES" && e.ToId == id && _nodes.TryGetValue(("Claim", e.FromId), out var n) && ReadMs(n) <= asOf);
        }

        private IReadOnlyDictionary<string, object?>[] QueryActiveClaims(string scopeKey, long asOf)
            => [.. _nodes.Where(kv => kv.Key.Label == "Claim" && kv.Value.GetValueOrDefault("scopeKey")?.ToString() == scopeKey && IsClaimActive(kv.Key.Id, asOf))
                .Select(static kv => (IReadOnlyDictionary<string, object?>)kv.Value)];

        private IReadOnlyDictionary<string, object?>[] QueryContradicted(string scopeKey, long asOf)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (fromId, relType, toId) in _edges)
            {
                if (relType == "CONTRADICTS" && IsClaimActive(fromId, asOf) && IsClaimActive(toId, asOf))
                {
                    ids.Add(fromId);
                    ids.Add(toId);
                }
            }
            return [.. ids.Select(id => _nodes[("Claim", id)]).Where(p => p.GetValueOrDefault("scopeKey")?.ToString() == scopeKey)];
        }

        private IReadOnlyDictionary<string, object?>[] QueryOpenQuestions(string scopeKey, long asOf)
            => [.. _nodes.Where(kv => kv.Key.Label == "Question"
                    && kv.Value.GetValueOrDefault("scopeKey")?.ToString() == scopeKey
                    && ReadMs(kv.Value) <= asOf
                    && !_edges.Any(e => e.RelType == "ANSWERS" && e.ToId == kv.Key.Id && IsClaimActive(e.FromId, asOf)))
                .Select(static kv => (IReadOnlyDictionary<string, object?>)kv.Value)];

        private static long ReadMs(Dictionary<string, object?> props)
            => props.GetValueOrDefault("recordedAtMs") is long l ? l : 0L;
    }
}
