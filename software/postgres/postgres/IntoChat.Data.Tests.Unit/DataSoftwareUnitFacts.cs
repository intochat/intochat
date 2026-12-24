using DigitalBrain;
using IntoChat.Data;
using IntoChat.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Postgres;
using IntoChat.Relate;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Data.Tests.Unit;

public sealed class DataSoftwareUnitFacts
{
    [Fact]
    public async Task PostgresSoftwareBootsInMemoryHarnessAndExposesDescriptors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<PostgresSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "owner",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new SoftwareId("postgres", "postgres"), PostgresSoftware.Descriptor.Id);
        Assert.Equal(new SoftwareId("relatedb", "relate"), RelateSoftware.Descriptor.Id);
    }

    [Fact]
    public void PostgresSoftwareDualOptionsBindingPrefersPrimaryOverLegacy()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Modules:postgres:Options:MaxPoolSize"] = "16",
                ["IntoChatOS:Modules:postgres:Options:ConnectionString"] = "Host=legacy",
                ["IntoChatOS:Software:postgres:postgres:MaxPoolSize"] = "64",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<PostgresSoftware, PostgresDataOptions, PostgresDataOptionsValidator>(config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<PostgresDataOptions>>().Value;
        Assert.Equal(64, options.MaxPoolSize);
        Assert.Equal("Host=legacy", options.ConnectionString);
    }

    [Fact]
    public async Task InMemoryGraphBCsrStoreRoundTripsValidPayloadsAndIgnoresShortOnes()
    {
        var ct = TestContext.Current.CancellationToken;
        IGraphBCsrStore store = new InMemoryGraphBCsrStore();
        var brain = new BrainId("alice");

        var shortPayload = new byte[16];
        await store.SaveSnapshotAsync(brain, shortPayload, ct);
        Assert.Null(await store.TryLoadSnapshotAsync(brain, ct));

        var validPayload = Enumerable.Range(0, 64).Select(static i => (byte)i).ToArray();
        await store.SaveSnapshotAsync(brain, validPayload, ct);
        var loaded = await store.TryLoadSnapshotAsync(brain, ct);
        Assert.NotNull(loaded);
        Assert.Equal(validPayload, loaded);
    }

    [Fact]
    public async Task InMemoryMemoryStoreEnforcesScopesSearchListAndDelete()
    {
        var ct = TestContext.Current.CancellationToken;
        IMemoryStore store = new InMemoryMemoryStore();
        var now = DateTimeOffset.UtcNow;

        var id1 = await store.UpsertAsync(new MemoryItem(
            Id: "m1",
            BrainId: "alice",
            ScopeId: "private",
            Kind: MemoryKind.Fact,
            Title: "Favorite Coffee",
            Content: "Alice prefers oat cortado.",
            InformationCid: null,
            Importance: 5,
            OccurredAt: now), ct);

        var id2 = await store.UpsertAsync(new MemoryItem(
            Id: "m2",
            BrainId: "alice",
            ScopeId: "shared",
            Kind: MemoryKind.Preference,
            Title: "Editor Theme",
            Content: "Dark mode with high contrast.",
            InformationCid: null,
            Importance: 3,
            OccurredAt: now), ct);

        Assert.Equal("m1", id1);
        Assert.Equal("m2", id2);

        // Scope enforcement: "shared" cannot read "private"
        Assert.Null(await store.GetAsync("alice", "m1", ["shared"], ct));
        Assert.NotNull(await store.GetAsync("alice", "m1", ["private"], ct));

        // Search respects allowed scopes
        var hits = await store.SearchAsync(new MemorySearchQuery("alice", "cortado", ["shared"]), ct);
        Assert.Empty(hits);

        hits = await store.SearchAsync(new MemorySearchQuery("alice", "cortado", ["private", "shared"]), ct);
        var hit = Assert.Single(hits);
        Assert.Equal("m1", hit.Item.Id);

        // ListByKind respects kind & scope
        var prefs = await store.ListByKindAsync("alice", ["shared"], MemoryKind.Preference, 10, ct);
        Assert.Single(prefs);
        Assert.Equal("m2", prefs[0].Id);

        // Delete removes item
        Assert.True(await store.DeleteAsync("alice", "m1", ct));
        Assert.False(await store.DeleteAsync("alice", "m1", ct));
        Assert.Null(await store.GetAsync("alice", "m1", ["private"], ct));
    }
}
