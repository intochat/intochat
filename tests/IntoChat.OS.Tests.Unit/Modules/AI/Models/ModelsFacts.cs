using System.Collections.Immutable;
using DigitalBrain.Capabilities.Compute;
using IntoChat.OS.Modules.AI.Generators;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Pricing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace IntoChat.OS.Tests.Unit.Modules.AI.Models;

public sealed class ModelsFacts
{
    // Copied from LLMModel.All, EmbeddingModel.All, TranscriptionModel.All, ImageModel.All,
    // and SystemOneModel.All before deletion so every retired marker and wire id keeps resolving.
    public static TheoryData<string, string> RetiredMarkers => new()
    {
        // LLMModel.All (19)
        { "IGpt56Sol", "gpt-5.6-sol" },
        { "IGpt56Terra", "gpt-5.6-terra" },
        { "IGpt56Luna", "gpt-5.6-luna" },
        { "IGpt54", "gpt-5.4" },
        { "IGpt54Mini", "gpt-5.4-mini" },
        { "IGpt54Nano", "gpt-5.4-nano" },
        { "IFable5", "claude-fable-5" },
        { "IOpus5", "claude-opus-5" },
        { "IOpus46", "claude-opus-4-6" },
        { "ISonnet5", "claude-sonnet-5" },
        { "ISonnet46", "claude-sonnet-4-6" },
        { "IHaiku45", "claude-haiku-4-5" },
        { "IGemini31Pro", "gemini-3.1-pro-preview" },
        { "IGemini36Pro", "gemini-3.6-pro" },
        { "IGemini36Flash", "gemini-3.6-flash" },
        { "IGrok46", "grok-4.6" },
        { "IDeepSeekV41Flash", "deepseek/deepseek-v4.1-flash" },
        { "IGemma4", "gemma4:e2b" },
        { "IQwen35", "qwen3.5:4b" },
        // EmbeddingModel.All (4)
        { "ITextEmbedding3Small", "text-embedding-3-small" },
        { "ITextEmbedding3Large", "text-embedding-3-large" },
        { "IGeminiEmbedding", "gemini-embedding-001" },
        { "IEmbeddingGemma", "embeddinggemma" },
        // TranscriptionModel.All (6)
        { "IGpt4oMiniTranscribe", "gpt-4o-mini-transcribe" },
        { "IGpt4oTranscribe", "gpt-4o-transcribe" },
        { "IWhisper1", "whisper-1" },
        { "IWhisperLargeV3Turbo", "whisper-large-v3-turbo" },
        { "IWhisperSmall", "whisper-small" },
        { "IWhisperTiny", "whisper-tiny" },
        // ImageModel.All (1)
        { "IGptImage1", "gpt-image-1" },
        // SystemOneModel.All (2)
        { "IJev", "jev-latest" },
        { "ILocalJev", "llama3.1" },
    };

    [Fact]
    public void KnownModelsCatalogDefaultsPricingAndProviders()
    {
        EveryRetiredMarkerAndLegacyAliasStillResolves();
        Assert.Equal(KnownModels.All.Count, KnownModels.All.Select(static m => m.Id).Distinct().Count());
        EveryDefaultIsACardWithTheRolesAbilities();
        Assert.All(KnownModels.Defaults.Device.Values, id => Assert.Equal(Where.Device, KnownModels.Find(id.Value)!.Where));
        PricesComeFromTheCards();
        UnknownIdsAreNotGuessed();
        Assert.Equal((Where.Device, Abilities.Speak, AiProvider.SherpaOnnx), (KnownModels.Kokoro82M.Where, KnownModels.Kokoro82M.Can, KnownModels.Kokoro82M.Provider));
        Assert.Equal(KnownModels.GptRealtime.Id, KnownModels.Defaults.Cloud[ModelRole.Talk]);
        Assert.False(KnownModels.Defaults.Device.ContainsKey(ModelRole.Talk));
        Assert.Equal(8, (int)AiProvider.Host);
        OpenRouterChineseFrontierPackModelsAreRegistered();
        GoogleGeminiSpeechAndLiveModelsAreRegistered();
    }

    private static void EveryRetiredMarkerAndLegacyAliasStillResolves()
    {
        foreach (var row in RetiredMarkers)
        {
            var (marker, id) = row.Data;
            Assert.Equal(id, KnownModels.Find(marker)!.Id.Value);
            Assert.Equal(id, KnownModels.Find("preset:" + marker)!.Id.Value);
            Assert.Equal(id, KnownModels.Find(id)!.Id.Value);
        }

        (string Alias, string ExpectedId)[] aliases =
        [
            ("gemma4-12b", "gemma4:12b"),
            ("sonnet-4.6", "claude-sonnet-4-6"),
            ("opus-4.6", "claude-opus-4-6"),
            ("gemini-3.1-pro", "gemini-3.1-pro-preview"),
            ("qwen2.5-coder", "qwen2.5-coder:14b"),
        ];
        foreach (var (alias, expectedId) in aliases)
        {
            Assert.Equal(expectedId, KnownModels.Find(alias)!.Id.Value);
        }
    }

    private static void EveryDefaultIsACardWithTheRolesAbilities()
    {
        foreach (var (role, id) in KnownModels.Defaults.Device.Concat(KnownModels.Defaults.Cloud))
        {
            var card = KnownModels.Find(id.Value);
            Assert.NotNull(card);
            Assert.True(card.Can.HasFlag(RoleNeeds.Of(role)), $"{role} -> {id}");
        }
    }

    private static void PricesComeFromTheCards()
    {
        var prices = new ModelPriceList();
        Assert.Equal(5_000_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-5.6-sol:input"));
        Assert.Equal(2_500_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-5.6-sol:cached"));
        Assert.Equal(20_000_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-5.6-sol:reasoning"));
        Assert.Equal(20_000_000L, prices.MicrosPerUnit(CostKind.Model, "gpt-5.6-sol:output"));
        Assert.Equal(0L, prices.MicrosPerUnit(CostKind.Model, "qwen3.5:4b:input"));
        Assert.Null(prices.MicrosPerUnit(CostKind.Model, "unknown-model:input"));
    }

    private static void UnknownIdsAreNotGuessed()
    {
        Assert.Null(KnownModels.Find("claude-made-up"));
        Assert.Null(KnownModels.Find("gpt-9"));
        Assert.Null(KnownModels.Find(null));
        Assert.Null(KnownModels.Find("   "));
    }

    private static void OpenRouterChineseFrontierPackModelsAreRegistered()
    {
        (string Id, Abilities Required)[] expected =
        [
            ("qwen/qwen3.8-27b", Abilities.Text | Abilities.Tools | Abilities.Reasoning),
            ("z-ai/glm-5.3", Abilities.Text | Abilities.Tools | Abilities.Reasoning),
            ("z-ai/glm-5.3-flash", Abilities.Text | Abilities.Tools),
            ("moonshotai/kimi-k3.1-pro", Abilities.Text | Abilities.Tools | Abilities.Vision | Abilities.Reasoning),
            ("minimax/minimax-m3.1-flash", Abilities.Text | Abilities.Tools),
        ];

        foreach (var (id, required) in expected)
        {
            var card = KnownModels.Find(id);
            Assert.NotNull(card);
            Assert.Equal(AiProvider.OpenRouter, card!.Provider);
            Assert.Equal(Where.Cloud, card.Where);
            Assert.True((card.Can & required) == required, $"{id} missing abilities {required}");
        }
    }

    private static void GoogleGeminiSpeechAndLiveModelsAreRegistered()
    {
        Assert.Equal((AiProvider.Google, Where.Cloud, Abilities.Speak),
            (KnownModels.Gemini38FlashTts.Provider, KnownModels.Gemini38FlashTts.Where, KnownModels.Gemini38FlashTts.Can));
        Assert.Equal((AiProvider.Google, Where.Cloud, Abilities.Speak),
            (KnownModels.Gemini38FlashLiteTts.Provider, KnownModels.Gemini38FlashLiteTts.Where, KnownModels.Gemini38FlashLiteTts.Can));
        Assert.Equal((AiProvider.Google, Where.Cloud, Abilities.Hear),
            (KnownModels.Gemini35Transcribe.Provider, KnownModels.Gemini35Transcribe.Where, KnownModels.Gemini35Transcribe.Can));
        Assert.Equal((AiProvider.Google, Where.Cloud, Abilities.Talk),
            (KnownModels.Gemini38Live.Provider, KnownModels.Gemini38Live.Where, KnownModels.Gemini38Live.Can));
    }
}

public sealed class ModelsGeneratorFacts
{
    private sealed class InMemoryAdditionalText(string path, string content) : AdditionalText
    {
        public override string Path => path;
        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(content);
    }

    [Fact]
    public void RejectsUnknownMemberWithICAI001()
    {
        var compilation = CSharpCompilation.Create("Test", options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var additional = ImmutableArray.Create<AdditionalText>(
            new InMemoryAdditionalText("models.json", """{"version":1,"models":[{"id":"a","member":"A","oops":1}]}"""));

        var driver = CSharpGeneratorDriver
            .Create(new ModelsGenerator())
            .AddAdditionalTexts(additional);

        driver = driver.RunGenerators(compilation, TestContext.Current.CancellationToken);
        var result = driver.GetRunResult();
        var diagnostic = Assert.Single(result.Diagnostics, static d => d.Id == "ICAI001");
        Assert.Contains("oops", diagnostic.GetMessage(), StringComparison.Ordinal);
    }
}
