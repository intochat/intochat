using DigitalBrain;
using IntoChat.Data;
using IntoChat.Memory;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Postgres;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Data.Tests.Integration;

public sealed class DataSoftwareIntegrationFacts
{
    [Fact]
    public async Task PostgresSoftwareBootsInOrleansTestClusterAndServesStoragePorts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<PostgresSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.OrleansTestCluster, harness.Mode);
        Assert.Equal(new BrainId("owner"), harness.Brain.Id);

        var services = new ServiceCollection();
        PostgresSoftware.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var csrStore = provider.GetRequiredService<IGraphBCsrStore>();
        var memoryStore = provider.GetRequiredService<IMemoryStore>();

        var payload = Enumerable.Repeat((byte)0x42, 48).ToArray();
        await csrStore.SaveSnapshotAsync(harness.Brain.Id, payload, ct);
        var loaded = await csrStore.TryLoadSnapshotAsync(harness.Brain.Id, ct);
        Assert.Equal(payload, loaded);

        var memId = await memoryStore.UpsertAsync(new MemoryItem(
            Id: "int-1",
            BrainId: harness.Brain.Id.Value,
            ScopeId: "owner",
            Kind: MemoryKind.Decision,
            Title: "Cluster Boot",
            Content: "Verified storage ports inside OrleansTestCluster.",
            InformationCid: null,
            Importance: 4,
            OccurredAt: DateTimeOffset.UtcNow), ct);

        var fetched = await memoryStore.GetAsync(harness.Brain.Id.Value, memId, ["owner"], ct);
        Assert.NotNull(fetched);
        Assert.Equal("Cluster Boot", fetched.Title);
    }
}
