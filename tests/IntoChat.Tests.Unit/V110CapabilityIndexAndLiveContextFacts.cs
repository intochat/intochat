using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
using Microsoft.Extensions.AI;
using Xunit;

namespace IntoChat.Tests.Unit;

public sealed class V110CapabilityIndexAndLiveContextFacts
{
    [Fact]
    public void AgentDefinitionDefaultsToIno()
    {
        var def = new AgentDefinition();
        Assert.Equal("Ino", def.DisplayName);
        Assert.Equal("warm, clear, and concise", def.Tone);
    }

    [Fact]
    public void CapabilityIndexReturnsZeroHitsForCasualGreeting()
    {
        var builtIns = CapabilityIndex.GetBuiltInDescriptors();
        var hits = CapabilityIndex.ScoreInMemory(builtIns, "Hey, who are you?");
        Assert.Empty(hits);
    }

    [Fact]
    public void CapabilityIndexMatchesSettingsAndGridCraftQueries()
    {
        var builtIns = CapabilityIndex.GetBuiltInDescriptors();

        var themeHits = CapabilityIndex.ScoreInMemory(builtIns, "Switch to dark mode");
        Assert.Contains(themeHits, static h => h.Capability.Id == "settings_update");

        var openHits = CapabilityIndex.ScoreInMemory(builtIns, "Open Book1.xlsx in GridCraft");
        Assert.Contains(openHits, static h => h.Capability.Id == "window_open");
    }

    [Fact]
    public async Task CapabilityRoutingContextProviderReturnsZeroToolsOnGreeting()
    {
        var provider = new CapabilityRoutingContextProvider(
            new CompositeEmbeddingGenerator(),
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: []);

        var selected = await provider.SelectToolsForQueryAsync("Hey, who are you?", TestContext.Current.CancellationToken);
        Assert.Empty(selected);
    }

    [Fact]
    public async Task CapabilityRoutingContextProvider_UsesCachedHybridCosineSimilarity()
    {
        var fakeEmbedder = new CountingSemanticEmbedder();
        var composite = new CompositeEmbeddingGenerator(fakeEmbedder);
        var provider = new CapabilityRoutingContextProvider(
            composite,
            new BrainId("owner"),
            AgentTurnAuthority.OwnerTrusted(),
            signalSink: null,
            contributors: []);

        // Query has ZERO lexical overlap with "window_open" ("spreadsheet" / "workbook" not in window_open keywords),
        // so it can only match via real hybrid cosine similarity.
        var first = await provider.SelectToolsForQueryAsync("launch my spreadsheet workbook", TestContext.Current.CancellationToken);
        Assert.Contains(first, static t => t.Name == "window_open");
        var callsAfterFirst = fakeEmbedder.CallCount;

        // Second query reuses cached descriptor embeddings (only embeds the new query text = +1 call).
        var second = await provider.SelectToolsForQueryAsync("display my spreadsheet workbook", TestContext.Current.CancellationToken);
        Assert.Contains(second, static t => t.Name == "window_open");
        Assert.Equal(callsAfterFirst + 1, fakeEmbedder.CallCount);
    }

    private sealed class CountingSemanticEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public int CallCount { get; private set; }

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = new List<Embedding<float>>();
            foreach (var value in values)
            {
                CallCount++;
                var vec = new float[CompositeEmbeddingGenerator.Dimensions];
                if (value.Contains("spreadsheet", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("window_open", StringComparison.OrdinalIgnoreCase)
                    || value.Contains("Open App or File", StringComparison.OrdinalIgnoreCase))
                {
                    vec[0] = 1f;
                }
                else
                {
                    vec[1] = 1f;
                }

                list.Add(new Embedding<float>(vec));
            }

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}
