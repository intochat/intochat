using IntoChat.Contracts;
using IntoChat.Sdk.UI.Screens;

namespace IntoChat.Software.Settings.Contracts;

[DefaultNeuronType("app.settings")]
public interface ISettingsScreen : IScreen;

[DefaultNeuronType("settings.general")]
public interface IGeneralSettingsScreen : IScreen;

[DefaultNeuronType("settings.ai")]
public interface IAiProvidersScreen : IScreen;

[DefaultNeuronType("settings.connections")]
public interface IConnectionsScreen : IScreen;

[DefaultNeuronType("settings.appearance")]
public interface IAppearanceScreen : IScreen;
