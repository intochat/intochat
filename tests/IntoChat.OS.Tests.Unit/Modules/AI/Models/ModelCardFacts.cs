using System.Text.Json;
using IntoChat.OS.Modules.AI.Models;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class ModelCardFacts
{
    [Fact]
    public void ModelIdIsABareJsonString()
    {
        var json = JsonSerializer.Serialize(new ModelId("qwen3.5:4b"), AiContractsJson.Default.ModelId);
        Assert.Equal("\"qwen3.5:4b\"", json);
        Assert.Equal(new ModelId("qwen3.5:4b"), JsonSerializer.Deserialize(json, AiContractsJson.Default.ModelId));
    }

    [Fact]
    public void ExistingProviderNumbersNeverMove()
    {
        Assert.Equal(0, (int)AiProvider.OpenAI);
        Assert.Equal(1, (int)AiProvider.Anthropic);
        Assert.Equal(2, (int)AiProvider.Google);
        Assert.Equal(3, (int)AiProvider.XAI);
        Assert.Equal(4, (int)AiProvider.Ollama);
        Assert.Equal(5, (int)AiProvider.FoundryLocal);
        Assert.Equal(6, (int)AiProvider.OpenRouter);
        Assert.Equal(7, (int)AiProvider.TypeSafe);
        Assert.Equal(8, (int)AiProvider.Host);
        Assert.Equal(9, (int)AiProvider.OpenAICompatible);
        Assert.Equal(10, (int)AiProvider.SherpaOnnx);
        Assert.Equal(11, (int)AiProvider.Device);
        Assert.Equal(12, (int)AiProvider.AzureFoundry);
        Assert.Equal(13, (int)AiProvider.LlamaCpp);
    }

    [Fact]
    public void IconKeyAndRoleNeedsMatchCanonicalVocabulary()
    {
        (AiProvider Provider, string Key)[] icons =
        [
            (AiProvider.OpenAI, "provider:openai"), (AiProvider.Anthropic, "provider:anthropic"),
            (AiProvider.Google, "provider:google"), (AiProvider.XAI, "provider:xai"),
            (AiProvider.Ollama, "provider:ollama"), (AiProvider.FoundryLocal, "provider:foundry"),
            (AiProvider.OpenRouter, "provider:openrouter"), (AiProvider.TypeSafe, "brand:intochat"),
            (AiProvider.Host, "brand:intochat"), (AiProvider.OpenAICompatible, "provider:openaicompatible"),
            (AiProvider.SherpaOnnx, "provider:sherpaonnx"), (AiProvider.LlamaCpp, "provider:llamacpp"),
        ];
        foreach (var (provider, key) in icons)
        {
            Assert.Equal(key, new ModelCard(new("x"), provider, "F", "N", Where.Device, Abilities.Text, Tier.Fast).IconKey());
        }

        (ModelRole Role, Abilities Expected)[] roles =
        [
            (ModelRole.Chat, Abilities.Text), (ModelRole.Think, Abilities.Text), (ModelRole.Fast, Abilities.Text),
            (ModelRole.Hear, Abilities.Hear), (ModelRole.Speak, Abilities.Speak), (ModelRole.Talk, Abilities.Talk),
            (ModelRole.Embed, Abilities.Embed), (ModelRole.Image, Abilities.Image),
        ];
        foreach (var (role, expected) in roles)
        {
            Assert.Equal(expected, RoleNeeds.Of(role));
        }
    }

    [Fact]
    public void RoleMapJsonUsesRoleNames()
    {
        var map = RoleMap.Empty with { Device = RoleMap.Empty.Device.Add(ModelRole.Chat, new("qwen3.5:4b")) };
        var json = JsonSerializer.Serialize(map, AiContractsJson.Default.RoleMap);
        Assert.Contains("\"Chat\":\"qwen3.5:4b\"", json, StringComparison.Ordinal);
        var roundTripped = JsonSerializer.Deserialize(json, AiContractsJson.Default.RoleMap);
        Assert.NotNull(roundTripped);
        Assert.Equal(new ModelId("qwen3.5:4b"), roundTripped.Device[ModelRole.Chat]);
    }

    [Fact]
    public void ModelCardJsonRoundTripsWithOptionalPriceAndBytes()
    {
        var card = new ModelCard(
            new("gpt-5.6-sol"),
            AiProvider.OpenAI,
            "GPT-5.6",
            "GPT-5.6 Sol",
            Where.Cloud,
            Abilities.Text | Abilities.Tools | Abilities.Vision,
            Tier.Deep,
            new ModelPrice(5.00m, 20.00m, CachedInputPerMTok: 2.50m, ReasoningPerMTok: 20.00m),
            Bytes: null);

        var json = JsonSerializer.Serialize(card, AiContractsJson.Default.ModelCard);
        var back = JsonSerializer.Deserialize(json, AiContractsJson.Default.ModelCard);
        Assert.Equal(card, back);
    }
}
