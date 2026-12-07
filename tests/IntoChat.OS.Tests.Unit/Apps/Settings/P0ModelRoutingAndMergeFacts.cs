using System.Text.Json.Nodes;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.AI;
using IntoChat.OS.Modules.AI.Agents.Context;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Apps.Settings;

public sealed class P0ModelRoutingAndMergeFacts
{
    private static readonly BrainId OwnerBrain = new("owner");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void SettingsStatesDefaultModelIsEmptyInsteadOfDeviceChatDefault()
    {
        Assert.Equal(string.Empty, new GeneralAppearanceState().DefaultModel);
        Assert.Equal(string.Empty, new ModelsBillingSettingsState().DefaultModel);
        Assert.Equal(string.Empty, new WorkspacePrivacySettingsState().DefaultModel);
    }

    [Fact]
    public async Task SavingGeneralPreferencesDoesNotPoisonSelectedChatModelWithGemma()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<UserSettingsNeuron>();

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var settings = os.Brain.Get<IUserSettings>("settings");
        await settings.SetRole(ModelRole.Chat, KnownModels.Sonnet5.Id);

        // Simulate GeneralAppearanceSettings saving an appearance/theme preference when its local state was not hydrated with Sonnet5.
        var store = new BrainPreferenceStore(settings);
        var staleGeneralState = new GeneralAppearanceState();
        var prefSave = SettingsViewRenderer.PrefSave(staleGeneralState, theme: "light", desktopTone: "slate");
        Assert.Null(prefSave.DefaultModel);

        var updated = await store.SaveAsync(prefSave, staleGeneralState, Ct);
        Assert.Equal(KnownModels.Sonnet5.Id.Value, updated.DefaultModel);
        Assert.Equal(KnownModels.Sonnet5.Id, updated.RoleOf(ModelRole.Chat));
        Assert.NotEqual(KnownModels.Gemma412B.Id, updated.RoleOf(ModelRole.Chat));
    }

    [Fact]
    public async Task UserSettingsSetRoleClearsStaleConversationInferenceModelOverride()
    {
        await using var os = TestOS.Local(o => o.DefaultBrain = OwnerBrain);
        os.Register<UserSettingsNeuron>();
        os.Register(typeof(AIModule).Assembly);

        using var person = os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain));

        var settings = os.Brain.Get<IUserSettings>("settings");
        await settings.SetInference(model: KnownModels.Gemma412B.Id.Value, temperature: 0.4f);

        var inferenceCtx = os.Brain.Get<IAgentContext>("context/conversation.inference");
        var before = await inferenceCtx.Read();
        var beforeEntry = Assert.Single(before.Entries, static e => e.Name == "inference");
        Assert.Equal(KnownModels.Gemma412B.Id.Value, JsonNode.Parse(beforeEntry.Text)!["model"]!.GetValue<string>());

        await settings.SetRole(ModelRole.Chat, KnownModels.Sonnet5.Id);

        var after = await inferenceCtx.Read();
        var afterEntry = Assert.Single(after.Entries, static e => e.Name == "inference");
        var afterJson = JsonNode.Parse(afterEntry.Text)!.AsObject();
        Assert.False(afterJson.ContainsKey("model"));
        Assert.Equal(0.4f, afterJson["temperature"]!.GetValue<float>(), precision: 3);
    }

    [Fact]
    public async Task ModelCatalogNeuronSetRoleAdmitsSettingsAppCaller()
    {
        var config = new ConfigurationBuilder().Build();
        TestOS? osRef = null;
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddOptions<AIOptions>();
        services.AddSingleton<IAiCredentials>(new FixedAiCredentials());
        services.AddSingleton<DigitalBrain.Capabilities.Compute.IPriceList, IntoChat.OS.Modules.AI.Pricing.ModelPriceList>();
        AIClients.Add(services);
        services.AddSingleton<DigitalBrain.Neurons.INeuronProxies>(_ => new TestOsProxies(osRef!));

        await using var sp = services.BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = sp;
        });
        osRef = os;
        os.Register(typeof(AIModule).Assembly);
        os.Register<UserSettingsNeuron>();

        var catalog = os.Get<IModelCatalog>(new NeuronId(OwnerBrain, "ai.models", "main"));
        var settings = os.Get<IUserSettings>(new NeuronId(OwnerBrain, "os.settings", "settings"));

        using (os.Edge.Enter(os.Edge.App("app.settings", new Actor.Person("owner", "owner"), OwnerBrain)))
        {
            await catalog.SetRole(ModelRole.Chat, KnownModels.Sonnet5.Id);
        }

        using (os.Edge.Enter(os.Edge.Person("owner", "owner", OwnerBrain)))
        {
            var stored = await settings.Read();
            Assert.Equal(KnownModels.Sonnet5.Id, stored.RoleOf(ModelRole.Chat));
        }
    }

    private sealed class TestOsProxies(TestOS os) : DigitalBrain.Neurons.INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class => os.Get<T>(id);
        public object Get(Type contract, NeuronId id) => throw new NotSupportedException();
    }
}
