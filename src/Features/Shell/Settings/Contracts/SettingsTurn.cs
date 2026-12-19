using IBrain = DigitalBrain.IBrain;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Components;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Apps.Settings;

public readonly record struct SettingsTurn(
    INeuronContext Context,
    IBrain Brain,
    BrainId? BrainId,
    ILogger Log)
{
    public Caller? Caller => Context.Caller;
    public TimeProvider Time => Context.Time;
    public IOffers Offers => Context.Offers;
    public IUserSettings UserSettings => Brain.Get<IUserSettings>("settings");
    public IAppearanceSettings? OptionalAppearance => OptionalNeuron<IAppearanceSettings>(IAppearanceSettings.DefaultKey);

    public T? OptionalNeuron<T>(string key) where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;

    public T? OptionalSingleton<T>() where T : class
        => DefaultNeuronTypeAttribute.Of(typeof(T)) is { } type && Context.ClassOf(type) is not null ? Brain.Get<T>() : null;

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
