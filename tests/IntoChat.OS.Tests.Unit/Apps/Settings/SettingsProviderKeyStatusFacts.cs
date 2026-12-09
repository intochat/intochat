using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI.Commands;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Entries;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

// The API keys page saves a key through IModelCatalog.SaveProviderCredential, which seals it into the brain's Identity
// entries (provider:{id}); no plain user variable is written. The page's status must come from that same store.
public sealed class SettingsProviderKeyStatusFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public async Task A_key_sealed_through_Identity_shows_as_configured_with_no_plain_variable()
    {
        const string reference = "secret://local/app.settings/default/api-keys/OPENAI_API_KEY";
        var vault = new ReferenceSecretVaultPort();
        vault.SetSecret(reference, "sk-live-openai-never-in-state");
        SealingModelCatalog.Identity = new RecordingProviderKeyStatus();
        await using var services = new ServiceCollection()
            .AddSingleton<ISecretVaultPort>(vault)
            .AddSingleton<IBrainProviderKeyStatus>(SealingModelCatalog.Identity)
            .BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = services)
            .RegisterCatalog()
            .Register<SealingModelCatalog>();
        os.RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("keys", null));

        await settings.SendChildCommandAsync($"models/{SettingsControls.ProviderKeyFormKey("openai")}", new Submit(
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["OPENAI_API_KEY"] = reference }), Brain);

        var view = System.Text.RegularExpressions.Regex.Unescape(await settings.ReadChildJsonAsync("models", Brain));
        Assert.Contains("Saved in vault", view, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-live-openai-never-in-state", view, StringComparison.Ordinal);
        Assert.Contains("Not set", view, StringComparison.Ordinal);
    }

    // Stands in for the AI module's catalog: SaveProviderCredential seals the key into Identity and leaves no user variable.
    [Neuron("ai.models"), StatelessNeuron]
    private sealed class SealingModelCatalog : Neuron, IModelCatalog
    {
        public static RecordingProviderKeyStatus Identity { get; set; } = new();
        public Task<ModelCard[]> List(Abilities need = Abilities.None) => Task.FromResult(KnownModels.All.ToArray());
        public Task<ModelId> Pick(ModelRole role, ModelId? turn = null) => Task.FromResult(turn ?? KnownModels.Qwen35.Id);
        public Task SetRole(ModelRole role, ModelId model) => Task.CompletedTask;
        public Task<RoleMap> Roles() => Task.FromResult(KnownModels.Defaults);
        public Task<ModelAvailability[]> Availability() => Task.FromResult(KnownModels.All.Select(c => new ModelAvailability(c.Id, true, null)).ToArray());
        public Task SaveProviderCredential(string provider, string credentialValue) { Identity.Seal(provider); return Task.CompletedTask; }
    }
}
