using DigitalBrain.Capabilities.Compute;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Pricing;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class ModelsDevRegistryFacts
{
    private const string SampleModelsDevJson = """
        {
          "openai": {
            "models": {
              "gpt-9-turbo": {
                "id": "gpt-9-turbo",
                "name": "GPT-9 Turbo",
                "tool_call": true,
                "reasoning": true,
                "structured_output": true,
                "modalities": {
                  "input": ["text", "image", "audio"],
                  "output": ["text", "audio"]
                },
                "cost": {
                  "input": 2.5,
                  "output": 10.0,
                  "cache_read": 0.5,
                  "reasoning": 12.0
                },
                "limit": {
                  "context": 256000
                }
              }
            }
          }
        }
        """;

    [Fact]
    public void ParseModelsDevJson_HydratesCapabilitiesContextAndPricing()
    {
        var parsed = ModelsDevRegistry.ParseModelsDevJson(SampleModelsDevJson);

        Assert.True(parsed.TryGetValue("gpt-9-turbo", out var card));
        Assert.Equal(AiProvider.OpenAI, card.Provider);
        Assert.Equal("GPT-9 Turbo", card.Name);
        Assert.Equal(256000, card.ContextWindowTokens);
        Assert.Equal(Tier.Deep, card.Tier);
        Assert.True((card.Can & Abilities.Tools) != 0);
        Assert.True((card.Can & Abilities.Reasoning) != 0);
        Assert.True((card.Can & Abilities.Vision) != 0);
        Assert.True((card.Can & Abilities.Hear) != 0);
        Assert.True((card.Can & Abilities.Speak) != 0);
        Assert.NotNull(card.Price);
        Assert.Equal(2.5m, card.Price!.InputPerMTok);
        Assert.Equal(10.0m, card.Price.OutputPerMTok);
        Assert.Equal(0.5m, card.Price.CachedInputPerMTok);
        Assert.Equal(12.0m, card.Price.ReasoningPerMTok);
    }

    [Fact]
    public void ModelPriceList_FallsBackToCachedModelsDevRegistryForNewModels()
    {
        var cachePath = Path.Combine(Path.GetTempPath(), $"models-dev-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(cachePath, SampleModelsDevJson);
            var registry = new ModelsDevRegistry(cachePath: cachePath);
            var prices = new ModelPriceList(registry);

            Assert.Equal(2_500_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-9-turbo:input"));
            Assert.Equal(10_000_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-9-turbo:output"));
            Assert.Equal(500_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-9-turbo:cached"));
            Assert.Equal(12_000_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-9-turbo:reasoning"));
        }
        finally
        {
            if (File.Exists(cachePath))
            {
                File.Delete(cachePath);
            }
        }
    }
}
