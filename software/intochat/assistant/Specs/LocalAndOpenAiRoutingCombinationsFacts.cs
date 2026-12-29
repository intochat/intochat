using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Software.Assistant.Internal;
using IntoChat.Software.Assistant.Internal.Providers;
using Xunit;

namespace IntoChat.Software.Assistant.Specs;

public sealed class LocalAndOpenAiRoutingCombinationsFacts
{
    [Fact]
    public void PollyResiliencePipelinesAreIsolatedPerProvider()
    {
        var factory = new SmartRoutingChatClientFactory(
            new OpenRouterHttpClient(new HttpClient()),
            new AnthropicHttpClient(new HttpClient()),
            new OpenAiHttpClient(new HttpClient()),
            new GoogleGeminiHttpClient(new HttpClient()),
            new CloudProHttpClient(new HttpClient()),
            new OllamaHttpClient(new HttpClient()));

        var openAiPipeline = factory.GetPipeline("openai");
        var ollamaPipeline = factory.GetPipeline("ollama");
        var llamaPipeline = factory.GetPipeline("llamacpp");

        Assert.NotSame(openAiPipeline, ollamaPipeline);
        Assert.NotSame(openAiPipeline, llamaPipeline);
        Assert.NotSame(ollamaPipeline, llamaPipeline);
        Assert.Same(openAiPipeline, factory.GetPipeline("OPENAI"));
    }

    [Fact]
    public void OfficialModelCatalogMatchesInstalledGgufAliasesAccurately()
    {
        var installed = new[]
        {
            "llamacpp/LFM3-1.7B-Uncensored-AD-Q4_K_M",
            "llamacpp/Qwen2.5-Coder-14B-Instruct-Uncensored.Q4_K_M",
        };

        Assert.True(OfficialModelCatalog.MatchesInstalledModel(OfficialModelCatalog.Lfm317BUncensored, installed));
        Assert.True(OfficialModelCatalog.MatchesInstalledModel(OfficialModelCatalog.Qwen25Coder14BUncensored, installed));
        Assert.False(OfficialModelCatalog.MatchesInstalledModel(OfficialModelCatalog.MiniCpm515BA25BUncensored, installed));
    }

    [Fact]
    public void ModelCatalogStateDefaultsToLocalFirst()
    {
        var state = new ModelCatalogState();
        Assert.Equal("local-first", state.RoutingProfile);
        Assert.Equal(RoutingProfile.LocalFirst, state.Profile);
    }
}
