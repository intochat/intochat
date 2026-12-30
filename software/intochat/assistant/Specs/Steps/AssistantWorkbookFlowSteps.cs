using IntoChat.Sdk.AI;
using IntoChat.Testing;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class AssistantWorkbookFlowSteps(AssistantWorld world) : IDisposable
{
    private ProviderRouterSnapshotDto? _snapshot;
    private TestMeterCollector? _meterCollector;

    [Given("the Assistant runtime is booted")]
    public Task GivenTheAssistantRuntimeIsBooted() => world.BootAsync();

    [When("OpenRouter and Ollama are configured and Anthropic is unconfigured in ModelCatalog")]
    public async Task WhenProvidersAreConfigured()
    {
        var models = world.Models;
        await models.SetProviderConfiguredAsync("openrouter", true);
        await models.SetProviderConfiguredAsync("ollama", true);
        await models.SetProviderConfiguredAsync("anthropic", false);
        _snapshot = await models.ReadRouterAsync();
    }

    [Then("reading the Provider Router snapshot selects {string} by default")]
    public void ThenRouterSelectsDefault(string expectedModelId)
    {
        Assert.NotNull(_snapshot);
        Assert.Equal(expectedModelId, _snapshot!.SelectedModelId);
    }

    [Then("{string} and {string} appear configured before unconfigured {string}")]
    public void ThenConfiguredAppearBeforeUnconfigured(string p1, string p2, string unconfigured)
    {
        Assert.NotNull(_snapshot);
        var list = _snapshot!.Providers;
        var idx1 = Array.FindIndex(list, p => p.ProviderId == p1);
        var idx2 = Array.FindIndex(list, p => p.ProviderId == p2);
        var idxOff = Array.FindIndex(list, p => p.ProviderId == unconfigured);

        Assert.True(idx1 >= 0 && list[idx1].IsConfigured);
        Assert.True(idx2 >= 0 && list[idx2].IsConfigured);
        Assert.True(idxOff >= 0 && !list[idxOff].IsConfigured);
        Assert.True(idx1 < idxOff && idx2 < idxOff, $"Expected {p1}({idx1}) and {p2}({idx2}) before unconfigured {unconfigured}({idxOff}).");
    }

    [When("the owner selects {string} in ModelCatalog")]
    public async Task WhenTheOwnerSelectsModel(string modelId)
    {
        _meterCollector?.Dispose();
        _meterCollector = new TestMeterCollector("intochat.ai.router.selected_provider");

        _snapshot = await world.Models.SelectRouterModelAsync(modelId);
    }

    [Then("the Provider Router snapshot selects {string} and records {string}")]
    public void ThenRouterSelectsModelAndRecordsMetric(string expectedModelId, string metricName)
    {
        Assert.Equal("intochat.ai.router.selected_provider", metricName);
        Assert.NotNull(_snapshot);
        Assert.Equal(expectedModelId, _snapshot!.SelectedModelId);
        Assert.True(_meterCollector!.GetLongSum(metricName) >= 1, $"Expected {metricName} >= 1");
    }

    public void Dispose()
    {
        _meterCollector?.Dispose();
        _meterCollector = null;
    }
}
