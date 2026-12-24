using IntoChat.Memory;
using IntoChat.Modules.AI.Memory;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Memory.Tests.Unit;

public sealed class MemorySoftwareUnitFacts
{
    [Fact]
    public void MemoryAssemblyHasZeroDirectNpgsqlCoupling()
    {
        var referencedAssemblies = typeof(MemorySoftware).Assembly.GetReferencedAssemblies();
        Assert.DoesNotContain(referencedAssemblies, static a =>
            a.Name is not null && a.Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MemorySoftwareDualOptionsBindingPrefersPrimaryOverLegacy()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Modules:memory:Options:DefaultSearchLimit"] = "12",
                ["IntoChatOS:Modules:memory:Options:MaxTurnSummaryLength"] = "2400",
                ["IntoChatOS:Software:intochat:memory:DefaultSearchLimit"] = "16",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<MemorySoftware, MemoryOptions, MemoryOptionsValidator>(config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<MemoryOptions>>().Value;
        Assert.Equal(16, options.DefaultSearchLimit);
        Assert.Equal(2_400, options.MaxTurnSummaryLength);
    }

    [Fact]
    public async Task MemorySoftwareBootsInMemoryHarnessAndServicesRoundTripScopedMemories()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<MemorySoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new SoftwareId("intochat", "memory"), MemorySoftware.Descriptor.Id);
        Assert.Equal(typeof(IBrainMemory).Assembly, MemorySoftware.Descriptor.ContractsAssembly);

        var store = harness.Services.GetRequiredService<IMemoryStore>();
        var authorizer = harness.Services.GetRequiredService<IMemoryScopeAuthorizer>();
        var embedder = harness.Services.GetRequiredService<IMemoryEmbedder>();

        var embedding = await embedder.EmbedAsync("Alice prefers oat cortado with Bob", ct);
        Assert.Equal(384, embedding.Length);

        Assert.True(await authorizer.CanWriteAsync("alice", "owner", principalId: null, ct));
        var ownerAccess = await authorizer.AuthorizeReadAsync("alice", "owner", principalId: null, ct);
        Assert.Empty(ownerAccess.AllowedScopes);

        var projectAccess = await authorizer.AuthorizeReadAsync("alice", "project-x", principalId: null, ct);
        Assert.Equal(["owner", "project-x"], projectAccess.AllowedScopes);

        var now = DateTimeOffset.UtcNow;
        var factId = await store.UpsertAsync(new MemoryItem(
            Id: "fact-1",
            BrainId: "alice",
            ScopeId: "owner",
            Kind: MemoryKind.Fact,
            Title: "Coffee Order",
            Content: "Alice prefers oat cortado with Bob.",
            InformationCid: null,
            Importance: 8,
            OccurredAt: now,
            Embedding: embedding), ct);

        _ = await store.UpsertAsync(new MemoryItem(
            Id: "rule-1",
            BrainId: "alice",
            ScopeId: "project-x",
            Kind: MemoryKind.Rule,
            Title: "Code Style",
            Content: "Prefer concise primary constructors.",
            InformationCid: null,
            Importance: 9,
            OccurredAt: now), ct);

        var hits = await store.SearchAsync(new MemorySearchQuery(
            BrainId: "alice",
            Text: "cortado",
            AllowedScopes: ownerAccess.AllowedScopes,
            QueryEmbedding: embedding,
            Person: "Bob"), ct);
        var hit = Assert.Single(hits);
        Assert.Equal(factId, hit.Item.Id);

        var rules = await store.ListByKindAsync("alice", projectAccess.AllowedScopes, MemoryKind.Rule, 10, ct);
        var rule = Assert.Single(rules);
        Assert.Equal("rule-1", rule.Id);

        // Scope isolation: "other-scope" cannot see "project-x"
        Assert.Null(await store.GetAsync("alice", "rule-1", ["other-scope"], ct));
        Assert.NotNull(await store.GetAsync("alice", "rule-1", projectAccess.AllowedScopes, ct));

        Assert.True(await store.DeleteAsync("alice", factId, ct));
        Assert.False(await store.DeleteAsync("alice", factId, ct));
    }
}
