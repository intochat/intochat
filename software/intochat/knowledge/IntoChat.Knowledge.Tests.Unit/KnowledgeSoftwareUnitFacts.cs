using System.Text.Json;
using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Software;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class KnowledgeSoftwareUnitFacts
{
    [Fact]
    public void KnowledgeAssemblyHasZeroForbiddenImplReferences()
    {
        var referencedNames = typeof(KnowledgeSoftware).Assembly
            .GetReferencedAssemblies()
            .Select(static a => a.Name)
            .Where(static n => !string.IsNullOrWhiteSpace(n))
            .ToArray();

        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Npgsql", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Ambystech.Relate", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n!.Contains("Microsoft.Extensions.AI", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.OS", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Software", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "IntoChat.Ino", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void KnowledgeSoftwareDualOptionsBindingPrefersPrimaryOverLegacy()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["IntoChatOS:Modules:knowledge:Options:MaxWaveHops"] = "5",
                ["IntoChatOS:Modules:knowledge:Options:IdleSleepDelaySeconds"] = "30",
                ["IntoChatOS:Software:intochat:knowledge:MaxWaveHops"] = "7",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSoftware<KnowledgeSoftware, KnowledgeOptions, KnowledgeOptionsValidator>(config);

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<KnowledgeOptions>>().Value;
        Assert.Equal(7, options.MaxWaveHops);
        Assert.Equal(30, options.IdleSleepDelaySeconds);
    }

    [Fact]
    public async Task KnowledgeSoftwareBootsInMemoryHarnessAndRoundTripsGraphBCsrAndPortablePack()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<KnowledgeSoftware>.StartAsync(
            SoftwareRuntimeMode.InMemory,
            defaultBrain: "alice",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.InMemory, harness.Mode);
        Assert.Equal(new SoftwareId("intochat", "knowledge"), KnowledgeSoftware.Descriptor.Id);
        Assert.Equal(typeof(IKnowledgeGraph).Assembly, KnowledgeSoftware.Descriptor.ContractsAssembly);

        var arenaHost = harness.Services.GetRequiredService<KnowledgeArenaHost>();
        var csrStore = harness.Services.GetRequiredService<IGraphBCsrStore>();
        var loader = harness.Services.GetRequiredService<ManifestKnowledgeLoader>();

        var knotId = await arenaHost.ObserveAsync(
            harness.Brain.Id,
            new KnotObservation(
                PrimaryKnotId: "zettel:coffee",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "preferences",
                TiedKnotIds: ["oat-cortado", "morning"],
                Summary: "Alice prefers oat cortado in the morning."),
            ct);
        Assert.Equal("zettel:coffee", knotId);

        var inhibited = await arenaHost.InhibitAsync(
            harness.Brain.Id,
            new KnotInhibition("zettel:coffee", ["dairy-milk"], -1.0f, "prefers oat"),
            ct);
        Assert.Equal(1, inhibited);

        var snapshotBytes = await csrStore.TryLoadSnapshotAsync(harness.Brain.Id, ct);
        Assert.NotNull(snapshotBytes);
        Assert.NotEmpty(snapshotBytes);

        var exported = await arenaHost.ExportPackAsync(harness.Brain.Id, "coffee-pack", "zettel", ct);
        Assert.Equal("coffee-pack", exported.PackId);
        Assert.NotEmpty(exported.Zettels);

        var packJson = JsonSerializer.Serialize(exported, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph);
        var manifest = new SoftwareManifest(new SoftwareId("intochat", "knowledge-test"), "1.0.0")
        {
            Knowledge = ["coffee-pack.json"],
        };

        var loadedCount = await loader.LoadFromManifestAsync(
            new BrainId("bob"),
            manifest,
            (_, _) => ValueTask.FromResult<string?>(packJson),
            ct);
        Assert.True(loadedCount > 0);

        var bobSnapshot = await arenaHost.SnapshotAsync(new BrainId("bob"), ct);
        Assert.True(bobSnapshot.NodeCount > 0);
    }

    [Fact]
    public void SpectralLaplacianBasisComputesCanonicalEmbedding()
    {
        var adjacency = new double[]
        {
            0, 1, 0,
            1, 0, 1,
            0, 1, 0,
        };

        var spectrum = SpectralLaplacianBasis.ComputeGraphSpectrum(adjacency, 3, targetEmbeddingDim: 8);
        Assert.Equal(3, spectrum.NormalizedEigenvalues.Length);
        Assert.Equal(8, spectrum.CanonicalSpectralEmbedding.Length);
    }
}
