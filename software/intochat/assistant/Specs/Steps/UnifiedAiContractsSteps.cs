using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Devices;
using IntoChat.Software.Assistant.Internal.Providers;
using IntoChat.Telemetry;
using Microsoft.Extensions.AI;
using Reqnroll;
using Xunit;

namespace IntoChat.Software.Assistant.Specs.Steps;

[Binding]
public sealed class UnifiedAiContractsSteps(AssistantWorld world)
{
    private readonly Dictionary<ModelRole, ResolvedRoute> _resolvedRoutes = [];
    private FakeRuntimeClientFactory? _foundry;
    private FakeRuntimeClientFactory? _llama;
    private FakeRuntimeClientFactory? _ollama;
    private AiModelRouter? _router;
    private RuntimeId _primarySelected;
    private RuntimeId _fallbackSelected;
    private readonly ConcurrentDictionary<string, long> _observedMetrics = new(StringComparer.Ordinal);

    [Given("an IModelRegistry with LocalFirst routing profile")]
    public async Task GivenModelRegistryWithLocalFirst()
    {
        await world.BootAsync();
        _ = await world.Models.SetProfileAsync(RoutingProfile.LocalFirst);
    }

    [When("resolving Light, Medium, Hard, Vision, Hear, Speak, Talk, and Embed roles")]
    public async Task WhenResolvingAll8Roles()
    {
        _resolvedRoutes.Clear();
        foreach (var role in Enum.GetValues<ModelRole>())
        {
            var required = RoleNeeds.Of(role);
            _resolvedRoutes[role] = await world.Models.ResolveAsync(role, required, minContextTokens: 16_384);
        }
    }

    [Then("each role resolves to a valid ResolvedRoute satisfying its required ModelAbilities")]
    public void ThenEachRoleResolvesToValidRoute()
    {
        Assert.Equal(8, _resolvedRoutes.Count);
        foreach (var (role, route) in _resolvedRoutes)
        {
            Assert.Equal(role, route.Role);
            Assert.False(string.IsNullOrWhiteSpace(route.ModelId.Value));
            Assert.False(string.IsNullOrWhiteSpace(route.Runtime.Value));
            var required = RoleNeeds.Of(role);
            Assert.Equal(required, route.Abilities & required);
            Assert.True(route.MaxContextTokens >= 16_384);
        }
    }

    [Given(@"registered IRuntimeClientFactory providers for FoundryLocal \(priority 100\), LlamaCpp \(priority 80\), and Ollama \(priority 50\)")]
    public void GivenRegisteredRuntimeFactories()
    {
        _foundry = new FakeRuntimeClientFactory(RuntimeId.FoundryLocal, priority: 100, isHealthy: true);
        _llama = new FakeRuntimeClientFactory(RuntimeId.LlamaCpp, priority: 80, isHealthy: true);
        _ollama = new FakeRuntimeClientFactory(RuntimeId.Ollama, priority: 50, isHealthy: true);
        _router = new AiModelRouter([_ollama, _llama, _foundry]);
    }

    [When("all three engines are healthy and offer compatible models")]
    public async Task WhenAllThreeEnginesAreHealthyAndThenFoundryFails()
    {
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, meterListener) =>
        {
            if (instrument.Meter.Name == IntoChatTelemetry.ServiceName)
            {
                meterListener.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, measurement, _, _) =>
            _observedMetrics.AddOrUpdate(instrument.Name, measurement, (_, prev) => prev + measurement));
        listener.Start();

        var (_, primaryRuntime) = await _router!.SelectClientAsync(
            ModelRole.Light,
            new ModelId("phi-4-mini"),
            ModelAbilities.Text);
        _primarySelected = primaryRuntime;

        _foundry!.IsHealthy = false;
        var (_, fallbackRuntime) = await _router.SelectClientAsync(
            ModelRole.Light,
            new ModelId("lfm3-1.7b-uncensored"),
            ModelAbilities.Text);
        _fallbackSelected = fallbackRuntime;
    }

    [Then("AiModelRouter selects FoundryLocal's MEAI IChatClient first and falls back to LlamaCpp if FoundryLocal is unhealthy")]
    public void ThenRouterSelectsFoundryThenFallsBackToLlamaCpp()
    {
        Assert.Equal(RuntimeId.FoundryLocal, _primarySelected);
        Assert.Equal(RuntimeId.LlamaCpp, _fallbackSelected);
        Assert.True(_observedMetrics.TryGetValue("intochat.ai.route_resolved", out var resolved) && resolved >= 2);
        Assert.True(_observedMetrics.TryGetValue("intochat.ai.engine_fallback", out var fallbacks) && fallbacks >= 1);
    }

    private sealed class FakeRuntimeClientFactory(RuntimeId runtimeId, int priority, bool isHealthy) : IRuntimeClientFactory
    {
        public RuntimeId RuntimeId { get; } = runtimeId;
        public int Priority { get; } = priority;
        public bool IsHealthy { get; set; } = isHealthy;

        public ValueTask<RuntimeHealth> ProbeAsync(CancellationToken ct = default)
            => ValueTask.FromResult(IsHealthy
                ? RuntimeHealth.Ready($"{RuntimeId.Value} healthy")
                : RuntimeHealth.Unavailable($"{RuntimeId.Value} unhealthy"));

        public bool Supports(ModelId modelId, ModelAbilities required) => true;

        public IChatClient CreateChatClient(ModelId modelId)
            => new ScriptedChatClient(new ChatResponseUpdate(ChatRole.Assistant, $"ok:{RuntimeId.Value}"));
    }
}
