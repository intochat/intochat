using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class FileSystemGraphBCsrStoreFacts
{
    [Fact]
    public async Task RestartRetentionPreservesAllNodesEdgesAndInhibitionAcrossHostRestart()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Path.Combine(Path.GetTempPath(), $"intochat-gbcs-{Guid.NewGuid():N}");
        var brain = new BrainId("restart-retention-brain");

        try
        {
            var initialStore = new FileSystemGraphBCsrStore(tempDir);
            var initialHost = new KnowledgeArenaHost(initialStore);

            await initialHost.ObserveAsync(
                brain,
                new KnotObservation(
                    PrimaryKnotId: "zettel:coffee",
                    Modality: KnotModality.Text,
                    ContentCasSha256: null,
                    EnvironmentAnchor: "preferences",
                    TiedKnotIds: ["oat-cortado", "morning"],
                    Summary: "Prefers oat cortado in the morning."),
                ct);

            var inhibited = await initialHost.InhibitAsync(
                brain,
                new KnotInhibition("zettel:coffee", ["dairy-milk"], -1.0f, "prefers oat"),
                ct);
            Assert.Equal(1, inhibited);

            await initialHost.PersistAsync(brain, ct);

            var beforeSnapshot = await initialHost.SnapshotAsync(brain, ct);
            var beforeArena = await initialHost.GetOrHydrateAsync(brain, ct);
            var beforeInhibition = beforeArena.GetEdgeWeight("zettel:coffee", "dairy-milk");

            Assert.True(beforeSnapshot.NodeCount > 0);
            Assert.True(beforeSnapshot.EdgeCount > 0);
            Assert.Equal(-1.0f, beforeInhibition);
            Assert.Single(Directory.GetFiles(tempDir, "*.gbcs"));
            Assert.Empty(Directory.GetFiles(tempDir, "*.tmp"));

            // Simulate host restart with a brand-new store & KnowledgeArenaHost against the same directory.
            var restartedStore = new FileSystemGraphBCsrStore(tempDir);
            var restartedHost = new KnowledgeArenaHost(restartedStore);

            var afterSnapshot = await restartedHost.SnapshotAsync(brain, ct);
            var afterArena = await restartedHost.GetOrHydrateAsync(brain, ct);
            var afterInhibition = afterArena.GetEdgeWeight("zettel:coffee", "dairy-milk");

            Assert.Equal(beforeSnapshot.NodeCount, afterSnapshot.NodeCount);
            Assert.Equal(beforeSnapshot.EdgeCount, afterSnapshot.EdgeCount);
            Assert.Equal(-1.0f, afterInhibition);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
