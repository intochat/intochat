using IntoChat.Contracts;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Settings.Contracts;

[NeuronAlias("app.settings"), DefaultNeuronType("app.settings")]
public interface ISettingsScreen : IScreen;

[NeuronAlias("settings.general"), DefaultNeuronType("settings.general")]
public interface IGeneralSettingsScreen : IScreen;

[NeuronAlias("settings.ai"), DefaultNeuronType("settings.ai")]
public interface IAiProvidersScreen : IScreen;

[NeuronAlias("settings.connections"), DefaultNeuronType("settings.connections")]
public interface IConnectionsScreen : IScreen;

[NeuronAlias("settings.appearance"), DefaultNeuronType("settings.appearance")]
public interface IAppearanceScreen : IScreen;
