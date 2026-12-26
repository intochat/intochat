using IntoChat.Sdk.Settings;
using IBrain = DigitalBrain.IBrain;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Contracts;
using IntoChat.Sdk.Connectors.Connections;
using IntoChat.Sdk.Sandbox;
using IntoChat.Sdk.Sandbox.Software;
using IntoChat.Sdk.Tools;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Keys;
using IntoChat.Sdk.Identity.Relay;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Settings.Internal.Settings.Contracts;

internal readonly record struct SettingsTurn(
    Caller? Caller,
    TimeProvider Time,
    IBrain Brain,
    BrainId? BrainId,
    ILogger Log,
    IResourceGrantStore? ResourceGrants = null)
{
    public IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    public IAppearanceSettings? OptionalAppearance => OptionalNeuron<IAppearanceSettings>(IAppearanceSettings.DefaultKey);

    public T? OptionalNeuron<T>(string key) where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && ContractGrainBridge.IsRegistered(type) ? Brain.Get<T>(key) : null;

    public T? OptionalSingleton<T>() where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && ContractGrainBridge.IsRegistered(type) ? Brain.Get<T>() : null;

    public async Task<TResult?> ReadOptionalAsync<TNeuron, TResult>(
        string key,
        Func<TNeuron, Task<TResult>> reader,
        string? note = null,
        TResult? fallback = default)
        where TNeuron : class
    {
        if (OptionalNeuron<TNeuron>(key) is not { } neuron)
        {
            return fallback;
        }

        try { return await reader(neuron); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.LogDebug(ex, "{Operation} optional in Settings.", note ?? typeof(TNeuron).Name);
            return fallback;
        }
    }

    public async Task<UserSettingsState?> TryReadUserSettingsAsync()
    {
        try { return await UserSettings.Read(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogDebug(ex, "IUserSettings optional."); return null; }
    }

    public async Task<bool> TrySetToggleVariableAsync(string key, bool isOn)
    {
        try { await UserSettings.SetVariable($"settings.toggle.{key}", isOn ? "true" : "false"); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.LogWarning(ex, "Could not persist toggle {Key}.", key); return false; }
        return true;
    }
}