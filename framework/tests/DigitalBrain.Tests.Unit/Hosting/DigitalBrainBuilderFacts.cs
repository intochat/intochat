using DigitalBrain.Hosting;
using DigitalBrain.State;
using Microsoft.Extensions.DependencyInjection;

namespace DigitalBrain.Tests.Unit.Hosting;

public sealed class DigitalBrainBuilderFacts
{
    private sealed class TestQwenCompass : IEmbeddingCompassCard
    {
        public static string ModelId => "qwen3.5:4b";
        public static int Dimensions => 768;
    }

    private sealed class TestGemmaCompass : IEmbeddingCompassCard
    {
        public static string ModelId => "embeddinggemma";
        public static int Dimensions => 768;
    }

    private sealed class TestFastModel : ICognitiveModelCard
    {
        public static string ModelId => "gpt-5.4-nano";
        public static string Vendor => "openai";
    }

    private sealed class TestReasoningModel : ICognitiveModelCard
    {
        public static string ModelId => "gpt-5.4";
        public static string Vendor => "openai";
    }

    private sealed class TestHearCard : ISpeechHearCard
    {
        public static string ModelId => "whisper-large-v3-turbo";
    }

    private sealed class TestSpeakCard : ISpeechSpeakCard
    {
        public static string ModelId => "kokoro-24k";
    }

    private sealed class FakeStorageSuite : IBrainStorageSuite
    {
        public string Name => "amnesic-ram";
        public bool IsVolatile => true;
        public bool Registered { get; private set; }
        public void Register(IServiceCollection services) => Registered = true;
    }

    [Fact]
    public void FluentBuilderComposesTypeSafeCompassesModelsSpeechAndStorageSuite()
    {
        var services = new ServiceCollection();
        var suite = new FakeStorageSuite();

        services.AddDigitalBrain("jarvis")
            .WithCompass<TestQwenCompass, TestGemmaCompass>()
            .WithFast<TestFastModel>()
            .WithReasoning<TestReasoningModel>()
            .WithSpeech<TestHearCard, TestSpeakCard>()
            .UseStorageSuite(suite)
            .WithResonanceEngine(o =>
            {
                o.MaxPropagationHops = 4;
                o.RowWeightBudget = 5.0f;
            });

        Assert.True(suite.Registered);
        using var provider = services.BuildServiceProvider();
        var blueprint = provider.GetRequiredService<DigitalBrainBlueprint>();

        Assert.Equal("jarvis", blueprint.Name);
        Assert.Equal(2, blueprint.Compasses.Count);
        Assert.Equal(("qwen3.5:4b", 768), blueprint.Compasses[0]);
        Assert.Equal(("embeddinggemma", 768), blueprint.Compasses[1]);
        Assert.Equal(("openai", "gpt-5.4-nano"), blueprint.Models[CognitiveModelRole.Fast]);
        Assert.Equal(("openai", "gpt-5.4"), blueprint.Models[CognitiveModelRole.Reasoning]);
        Assert.Equal("whisper-large-v3-turbo", blueprint.HearModelId);
        Assert.Equal("kokoro-24k", blueprint.SpeakModelId);
        Assert.Equal("amnesic-ram", blueprint.StorageSuiteName);
        Assert.Equal(4, blueprint.Resonance.MaxPropagationHops);
        Assert.Equal(5.0f, blueprint.Resonance.RowWeightBudget);
    }
}
