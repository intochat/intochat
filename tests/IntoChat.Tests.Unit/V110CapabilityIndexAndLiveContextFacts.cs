using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Assistant.Internal.Capabilities;
using IntoChat.Software.Assistant.Internal.Context;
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
}
