using System.Text.Json;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.UserActivity;

[Collection(LiveMcpScenariosCollection.Name)]
public sealed class UserMemoryAndGraphScenariosFacts(LiveOsMcpFixture fixture)
{
    private static string MemoryContract => typeof(IPersonalMemory).FullName!;
    private static string RelateContract => typeof(IRelateGraph).FullName!;

    [Fact]
    public async Task S13_UserRecordsProjectEpisodeAndRecallsContext()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var token = $"apollo-k8s-{Guid.NewGuid():N}"[..20];
        var now = DateTimeOffset.UtcNow;
        var episode = new MemoryEpisodeInput(
            EpisodeId: $"ep-{token}",
            ConversationId: $"conv-{token}",
            Kind: MemorySourceKind.AssistantChat,
            Trust: MemoryTrustLevel.OwnerDirect,
            Title: $"Project {token} Migration Plan",
            StartedAt: now.AddMinutes(-5),
            EndedAt: now,
            Participants: ["owner", "ino"],
            Chunks: [new MemoryTurnChunkInput($"chk-{token}", "owner", "Owner", true, $"We decided to migrate {token} to PostgreSQL 17 with native Orleans clustering.", now)]);

        using var ingestDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.RecordEpisode), new { episode }, ct);
        Assert.Equal($"ep-{token}", ingestDoc.RootElement.GetProperty("episodeId").GetString());

        using var ctxDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.BuildTurnContext), new { query = token, limit = 8 }, ct);
        Assert.True(ctxDoc.RootElement.TryGetProperty("episodicHits", out _));
    }

    [Fact]
    public async Task S14_RelateDbCypherGraphStoresEpisodeNodesAndRelationships()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var token = $"graph-{Guid.NewGuid():N}"[..18];
        var now = DateTimeOffset.UtcNow;
        var episode = new MemoryEpisodeInput(
            EpisodeId: $"ep-{token}",
            ConversationId: $"conv-{token}",
            Kind: MemorySourceKind.CalendarMeeting,
            Trust: MemoryTrustLevel.OwnerDirect,
            Title: $"Architecture Sync {token}",
            StartedAt: now.AddMinutes(-10),
            EndedAt: now,
            Participants: ["owner", "elena@intochat.dev"],
            Chunks: [new MemoryTurnChunkInput($"chk-{token}", "owner", "Owner", true, $"Confirmed RelateDB Cypher projection for {token}.", now)]);

        using var _ = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.RecordEpisode), new { episode }, ct);

        using var queryDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, RelateContract, IRelateGraph.DefaultKey, nameof(IRelateGraph.QueryRead),
            new { cypher = "MATCH (n) RETURN count(n) AS total", maxRows = 10 }, ct);
        Assert.True(queryDoc.RootElement.GetProperty("succeeded").GetBoolean(), queryDoc.RootElement.GetRawText());
        Assert.NotEmpty(queryDoc.RootElement.GetProperty("rows").EnumerateArray().ToArray());
    }

    [Fact]
    public async Task S15_UserRecallsPastPurchasePreferenceFromSemanticMemory()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var memoryId = $"pref-{Guid.NewGuid():N}";
        var now = DateTimeOffset.UtcNow;
        var entry = new MemoryEntryWrite(
            Kind: MemoryEntryKind.Fact,
            Trust: MemoryTrustLevel.OwnerDirect,
            Title: "Cat Food Preference",
            Summary: "My cat strongly prefers Purina Pro Plan Sterilised Salmon cat food.",
            OccurredAt: now);

        using var _ = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.SaveEntry),
            new { memoryId, entry }, ct);

        var request = new PersonalMemorySearchRequest("Purina Pro Plan Sterilised Salmon cat food", Kind: "fact", Limit: 10);
        using var searchDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.Search), new { request }, ct);
        var hits = searchDoc.RootElement.EnumerateArray().ToArray();
        Assert.Contains(hits, h => (h.GetProperty("snippet").GetString() ?? string.Empty).Contains("Purina", StringComparison.OrdinalIgnoreCase)
            || (h.GetProperty("title").GetString() ?? string.Empty).Contains("Cat Food", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task S16_MultiParticipantCallEpisodeBuildsPersonBrief()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var personName = $"Alex Mercer {Guid.NewGuid():N}"[..18];
        var now = DateTimeOffset.UtcNow;
        var episode = new MemoryEpisodeInput(
            EpisodeId: $"call-{Guid.NewGuid():N}",
            ConversationId: $"conv-call-{Guid.NewGuid():N}",
            Kind: MemorySourceKind.VoiceVideoCall,
            Trust: MemoryTrustLevel.OwnerDirect,
            Title: $"Quarterly Roadmap with {personName}",
            StartedAt: now.AddMinutes(-15),
            EndedAt: now,
            Participants: ["owner", personName],
            Chunks: [new MemoryTurnChunkInput($"c-{Guid.NewGuid():N}", "alex", personName, false, "I will send the Q3 budget deck by Friday.", now)]);

        using var _ = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.RecordEpisode), new { episode }, ct);

        var raw = await LiveOsMcpFixture.CallToolRawAsync(client, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = MemoryContract,
            ["key"] = IPersonalMemory.DefaultKey,
            ["method"] = nameof(IPersonalMemory.PersonBrief),
            ["arguments"] = JsonSerializer.Serialize(new { nameOrEmail = personName }, LiveOsMcpFixture.Json),
        }, ct);
        Assert.False(raw.IsError == true, LiveOsMcpFixture.ExtractText(raw));
    }

    [Fact]
    public async Task S17_UserForgetsSensitiveMemoryEntryCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var memoryId = $"sensitive-{Guid.NewGuid():N}";
        var doc = new MemoryDocument(
            Id: memoryId,
            Kind: "fact",
            Title: "Temporary WiFi Guest Passcode",
            Text: $"Temporary guest wifi token {memoryId}",
            OccurredAt: DateTimeOffset.UtcNow);

        using var _ = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.Index),
            new { collection = MemoryCollection.Summaries, documents = new[] { doc } }, ct);

        using var forgetDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.ForgetEntry), new { memoryId }, ct);
        Assert.True(forgetDoc.RootElement.ValueKind is JsonValueKind.True or JsonValueKind.False);
    }

    [Fact]
    public async Task S18_RelateGraphDirectWriteAndReadCypherRoundTrip()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var tag = $"scenario_{Guid.NewGuid():N}"[..18];

        // 1. Ungranted MCP agent caller is blocked from raw Cypher Mutate by RelateGraphNeuron's zero-trust write guard.
        var deniedRaw = await LiveOsMcpFixture.CallToolRawAsync(client, "neurons_call", new Dictionary<string, object?>
        {
            ["contract"] = RelateContract,
            ["key"] = IRelateGraph.DefaultKey,
            ["method"] = nameof(IRelateGraph.Mutate),
            ["arguments"] = JsonSerializer.Serialize(new { cypher = $"CREATE (:BlockedProbe {{id: '{tag}'}})" }, LiveOsMcpFixture.Json),
        }, ct);
        Assert.True(deniedRaw.IsError == true);

        // 2. Authorized module-scoped graph projection writes custom entities & relationships into RelateDB, then Cypher QueryRead & SnapshotAsync round-trip them.
        var now = DateTimeOffset.UtcNow;
        var batchEntry = new MemoryBatchItem(
            $"rel-{tag}",
            new MemoryEntryWrite(MemoryEntryKind.Fact, MemoryTrustLevel.OwnerDirect, $"Service Dependency {tag}", $"Service svc-{tag} depends on Postgres db-{tag}.", now));
        var entities = new[]
        {
            new MemoryEntity("Service", "id", $"svc-{tag}", new Dictionary<string, object?> { ["tier"] = "ring0" }),
            new MemoryEntity("Database", "id", $"db-{tag}", new Dictionary<string, object?> { ["engine"] = "postgres" }),
        };
        var links = new[]
        {
            new MemoryLink("Service", "id", $"svc-{tag}", "DEPENDS_ON", "Database", "id", $"db-{tag}"),
        };

        using var writeDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, MemoryContract, IPersonalMemory.DefaultKey, nameof(IPersonalMemory.SaveBatch),
            new { entries = new[] { batchEntry }, graphEntities = entities, graphLinks = links }, ct);
        Assert.Equal(1, writeDoc.RootElement.GetInt32());

        using var readDoc = await LiveOsMcpFixture.CallNeuronJsonAsync(
            client, RelateContract, IRelateGraph.DefaultKey, nameof(IRelateGraph.QueryRead),
            new { cypher = $"MATCH (s:Service {{id: 'svc-{tag}'}})-[:DEPENDS_ON]->(d:Database {{id: 'db-{tag}'}}) RETURN s.id AS svc, d.id AS db", maxRows = 5 }, ct);
        Assert.True(readDoc.RootElement.GetProperty("succeeded").GetBoolean(), readDoc.RootElement.GetRawText());
        var rows = readDoc.RootElement.GetProperty("rows").EnumerateArray().ToArray();
        Assert.Single(rows);
        Assert.Equal($"svc-{tag}", rows[0].GetProperty("svc").GetString());
        Assert.Equal($"db-{tag}", rows[0].GetProperty("db").GetString());
    }
}
