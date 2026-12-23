using IntoChat.Capabilities.Secrets;
using IntoChat.Neurons;
using IntoChat.Testing;
using IntoChat.Apps.Settings;
using IntoChat.Apps.Settings.Fields;
using IntoChat.Modules.AI.Models;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Apps.Tests.Unit.Settings;

public sealed class SettingsProviderKeyStatusFacts
{
    private static readonly BrainId Brain = new("local");

    [Fact]
    public async Task A_key_sealed_through_Identity_shows_as_configured_with_no_plain_variable()
    {
        const string reference = "secret://local/app.settings/default/api-keys/OPENAI_API_KEY";
        var vault = new ReferenceSecretVaultPort();
        vault.SetSecret(reference, "sk-live-openai-never-in-state");
        var brainVault = new RecordingBrainVault();
        SealingModelCatalog.Vault = brainVault;
        StubVaultNeuron.Vault = brainVault;
        await using var services = new ServiceCollection()
            .AddSingleton<ISecretVaultPort>(vault)
            .BuildServiceProvider();
        await using var os = TestHost.Local(o => o.Services = services)
            .RegisterCatalog()
            .Register<SealingModelCatalog>()
            .Register<StubVaultNeuron>();
        os.RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate("keys", null));

        await settings.SendChildCommandAsync("models", new SettingsSubmitForm(
            SettingsControls.ProviderKeyFormKey("openai"),
            new Dictionary<string, string>(),
            new Dictionary<string, string> { ["OPENAI_API_KEY"] = reference }), Brain);

        var view = System.Text.RegularExpressions.Regex.Unescape(await settings.ReadChildJsonAsync("models", Brain));
        Assert.Contains("Saved in vault", view, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-live-openai-never-in-state", view, StringComparison.Ordinal);
        Assert.Contains("Not set", view, StringComparison.Ordinal);
    }

    [Neuron("ai.models"), StatelessNeuron]
    private sealed class SealingModelCatalog : Neuron, IModelCatalog
    {
        public static RecordingBrainVault Vault { get; set; } = new();
        public Task<ModelCard[]> List(Abilities need = Abilities.None) => Task.FromResult(KnownModels.All.ToArray());
        public Task<ModelId> Pick(ModelRole role, ModelId? turn = null) => Task.FromResult(turn ?? KnownModels.Qwen35.Id);
        public Task SetRole(ModelRole role, ModelId model) => Task.CompletedTask;
        public Task<RoleMap> Roles() => Task.FromResult(KnownModels.Defaults);
        public Task<ModelAvailability[]> Availability() => Task.FromResult(KnownModels.All.Select(c => new ModelAvailability(c.Id, true, null)).ToArray());
        public Task SaveProviderCredential(string provider, string credentialValue) { Vault.Seal(provider, credentialValue); return Task.CompletedTask; }
    }

    [Neuron(IntoChat.Host.Vault.IVault.Type), StatelessNeuron]
    private sealed class StubVaultNeuron : Neuron, IntoChat.Host.Vault.IVault
    {
        public static RecordingBrainVault Vault { get; set; } = new();
        public Task<SecretRef> Set(string name, string label, string value) => Vault.Set(name, label, value);
        public Task Remove(string name) => Vault.Remove(name);
        public Task<IntoChat.Host.Vault.SecretMetadata[]> List() => Vault.List();
        public Task<string> Resolve(SecretRef secret) => Vault.Resolve(secret);
        public Task<string[]> Values() => Vault.Values();
        public Task<long> Version() => Vault.Version();
    }
}
