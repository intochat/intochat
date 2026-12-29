using IntoChat.Contracts;
using IntoChat.Sdk.UI.Screens;
using Orleans;

namespace IntoChat.Software.Settings.Contracts;

[NeuronAlias("app.settings"), DefaultNeuronType("app.settings")]
public interface ISettingsScreen : IScreen;

[NeuronAlias("app.vault-prompt"), DefaultNeuronType("app.vault-prompt")]
public interface ISecureVaultWindowScreen : IScreen;

[NeuronAlias("app.onboarding"), DefaultNeuronType("app.onboarding")]
public interface IOnboardingScreen : IScreen;

[NeuronAlias("settings.general"), DefaultNeuronType("settings.general")]
public interface IGeneralSettingsScreen : IScreen;

[NeuronAlias("settings.ai"), DefaultNeuronType("settings.ai")]
public interface IAiProvidersScreen : IScreen;

[NeuronAlias("settings.connections"), DefaultNeuronType("settings.connections")]
public interface IConnectionsScreen : IScreen;

[NeuronAlias("settings.appearance"), DefaultNeuronType("settings.appearance")]
public interface IAppearanceScreen : IScreen;

[NeuronAlias("settings.companion"), DefaultNeuronType("settings.companion")]
public interface ICompanionSettingsScreen : IScreen;

[GenerateSerializer, Alias("settings.vault-secret-summary")]
public sealed record VaultSecretSummary(
    [property: Id(0)] string Name,
    [property: Id(1)] string Label,
    [property: Id(2)] string MaskedTail,
    [property: Id(3)] int Revision = 1);
